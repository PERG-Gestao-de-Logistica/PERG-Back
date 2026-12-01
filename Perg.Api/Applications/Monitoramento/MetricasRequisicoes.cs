using System.Collections.Concurrent;
using System.Text.Json;
using StackExchange.Redis;

namespace Perg.Api.Applications.Monitoramento
{
    // Métricas de tráfego da API (tela Tráfego e API do backoffice).
    // Cada minuto vira um "balde" em memória com contagens por status, histograma de latência e totais por endpoint.
    // Minutos fechados vão para o Redis (24 h) para sobreviver a um restart; sem Redis, ficam só na memória.
    public class MetricasRequisicoes
    {
        // Limites do histograma de latência (ms); o p95 é estimado pelo limite da faixa
        public static readonly int[] Faixas = { 5, 10, 25, 50, 75, 100, 150, 200, 300, 400, 500, 750, 1000, 1500, 2000, 3000, 5000, 10000, int.MaxValue };
        private static readonly TimeSpan Retencao = TimeSpan.FromHours(25);
        private const string PrefixoRedis = "perg:metricas:";

        private readonly ConcurrentDictionary<long, Balde> _baldes = new();
        private readonly IServiceProvider _servicos;
        private readonly ILogger<MetricasRequisicoes> _logger;
        private long _ultimoMinutoSalvo;

        public MetricasRequisicoes(IServiceProvider servicos, ILogger<MetricasRequisicoes> logger)
        {
            _servicos = servicos;
            _logger = logger;
        }

        public void Registrar(string endpoint, int status, double milissegundos, Guid? empresaId = null)
        {
            DateTime agora = DateTime.UtcNow;
            long minuto = Minuto(agora);
            Balde balde = _baldes.GetOrAdd(minuto, m => new Balde { Minuto = m });
            balde.Somar(endpoint, status, milissegundos, agora.Second, empresaId);

            // Virou o minuto: salva os anteriores no Redis e limpa o que passou da retenção
            if (minuto != Interlocked.Exchange(ref _ultimoMinutoSalvo, minuto))
            {
                _ = Task.Run(() => SalvarFechados(minuto));
            }
        }

        // Baldes do período (memória + Redis para o que se perdeu num restart)
        public List<Balde> Consultar(DateTime desde)
        {
            long de = Minuto(desde), ate = Minuto(DateTime.UtcNow);
            var resultado = _baldes.Where(b => b.Key >= de).Select(b => b.Value.Copia()).ToDictionary(b => b.Minuto);

            IDatabase? redis = Redis();
            if (redis != null)
            {
                try
                {
                    var faltando = new List<long>();
                    for (long m = de; m <= ate; m++) if (!resultado.ContainsKey(m)) faltando.Add(m);
                    if (faltando.Count > 0)
                    {
                        RedisValue[] valores = redis.StringGet(faltando.Select(m => (RedisKey)(PrefixoRedis + m)).ToArray());
                        for (int i = 0; i < faltando.Count; i++)
                        {
                            if (valores[i].IsNullOrEmpty) continue;
                            Balde? b = JsonSerializer.Deserialize<Balde>(valores[i].ToString());
                            if (b != null) resultado[b.Minuto] = b;
                        }
                    }
                }
                catch (Exception ex) when (ex is RedisException or TimeoutException or JsonException)
                {
                    _logger.LogWarning("Não foi possível ler as métricas do Redis: {Erro}", ex.Message);
                }
            }
            return resultado.Values.OrderBy(b => b.Minuto).ToList();
        }

        public static long Minuto(DateTime utc) => utc.Ticks / TimeSpan.TicksPerMinute;
        public static DateTime DoMinuto(long minuto) => new(minuto * TimeSpan.TicksPerMinute, DateTimeKind.Utc);

        private void SalvarFechados(long minutoAtual)
        {
            long limite = Minuto(DateTime.UtcNow - Retencao);
            foreach (long antigo in _baldes.Keys.Where(k => k < limite).ToList()) _baldes.TryRemove(antigo, out _);

            IDatabase? redis = Redis();
            if (redis == null) return;
            try
            {
                foreach (var (minuto, balde) in _baldes.Where(b => b.Key < minutoAtual && !b.Value.Salvo))
                {
                    redis.StringSet(PrefixoRedis + minuto, JsonSerializer.Serialize(balde.Copia()), Retencao);
                    balde.Salvo = true;
                }
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                _logger.LogWarning("Não foi possível salvar as métricas no Redis: {Erro}", ex.Message);
            }
        }

        private IDatabase? Redis()
        {
            var conexao = _servicos.GetService<IConnectionMultiplexer>();
            return conexao is { IsConnected: true } ? conexao.GetDatabase() : null;
        }

        public class Balde
        {
            private readonly object _trava = new();

            public long Minuto { get; set; }
            public int Total { get; set; }
            public int Status2xx { get; set; }
            public int Status3xx { get; set; }
            public int Status4xx { get; set; }
            public int Status5xx { get; set; }
            public int[] Latencias { get; set; } = new int[Faixas.Length];
            public int PicoPorSegundo { get; set; }
            public Dictionary<int, int> PorSegundo { get; set; } = new();
            public Dictionary<string, MetricaEndpoint> Endpoints { get; set; } = new();
            // Requisições por loja (token da loja ou chave de API), para achar picos de uso
            public Dictionary<Guid, int> Empresas { get; set; } = new();
            [System.Text.Json.Serialization.JsonIgnore] public bool Salvo { get; set; }

            public void Somar(string endpoint, int status, double ms, int segundo, Guid? empresaId)
            {
                int faixa = FaixaDe(ms);
                lock (_trava)
                {
                    Total++;
                    if (status >= 500) Status5xx++;
                    else if (status >= 400) Status4xx++;
                    else if (status >= 300) Status3xx++;
                    else Status2xx++;
                    Latencias[faixa]++;

                    PorSegundo[segundo] = PorSegundo.GetValueOrDefault(segundo) + 1;
                    PicoPorSegundo = Math.Max(PicoPorSegundo, PorSegundo[segundo]);

                    if (!Endpoints.TryGetValue(endpoint, out MetricaEndpoint? e)) Endpoints[endpoint] = e = new MetricaEndpoint();
                    e.Requisicoes++;
                    if (status >= 500) e.Erros5xx++;
                    e.Latencias[faixa]++;
                    if (empresaId.HasValue) Empresas[empresaId.Value] = Empresas.GetValueOrDefault(empresaId.Value) + 1;
                    Salvo = false;
                }
            }

            public Balde Copia()
            {
                lock (_trava)
                {
                    return new Balde
                    {
                        Minuto = Minuto,
                        Total = Total,
                        Status2xx = Status2xx,
                        Status3xx = Status3xx,
                        Status4xx = Status4xx,
                        Status5xx = Status5xx,
                        Latencias = (int[])Latencias.Clone(),
                        PicoPorSegundo = PicoPorSegundo,
                        PorSegundo = new Dictionary<int, int>(),
                        Empresas = new Dictionary<Guid, int>(Empresas),
                        Endpoints = Endpoints.ToDictionary(e => e.Key, e => new MetricaEndpoint
                        {
                            Requisicoes = e.Value.Requisicoes,
                            Erros5xx = e.Value.Erros5xx,
                            Latencias = (int[])e.Value.Latencias.Clone()
                        })
                    };
                }
            }
        }

        public class MetricaEndpoint
        {
            public int Requisicoes { get; set; }
            public int Erros5xx { get; set; }
            public int[] Latencias { get; set; } = new int[Faixas.Length];
        }

        public static int FaixaDe(double ms)
        {
            for (int i = 0; i < Faixas.Length; i++) if (ms <= Faixas[i]) return i;
            return Faixas.Length - 1;
        }

        // Percentil pelo histograma: limite superior da faixa onde ele cai
        public static int? Percentil(int[] latencias, double p)
        {
            int total = latencias.Sum();
            if (total == 0) return null;
            int alvo = (int)Math.Ceiling(total * p), acumulado = 0;
            for (int i = 0; i < latencias.Length; i++)
            {
                acumulado += latencias[i];
                if (acumulado >= alvo) return Faixas[i] == int.MaxValue ? Faixas[i - 1] : Faixas[i];
            }
            return null;
        }
    }
}
