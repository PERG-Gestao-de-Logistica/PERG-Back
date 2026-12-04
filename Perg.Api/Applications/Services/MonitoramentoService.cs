using System.Diagnostics;
using Confluent.Kafka;
using Perg.Api.Applications.Eventos;
using Perg.Api.Applications.Monitoramento;
using Perg.Api.Domains.Enums;
using Perg.Api.DTOs;
using Perg.Api.DTOs.BackofficeDto;
using Perg.Api.Interfaces;
using StackExchange.Redis;

namespace Perg.Api.Applications.Services
{
    // Telas Processamento e Visão geral (status dos serviços) do backoffice
    public class MonitoramentoService
    {
        // Fila "parada": a mensagem mais antiga esperando há mais que isso vira Atenção
        private static readonly TimeSpan LimiteAtraso = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan IntervaloSerie = TimeSpan.FromMinutes(5);
        private const int PontosSerie = 12; // última hora
        public const int LimiteP95Ms = 600;

        // Checagens caras (Kafka, disco) ficam guardadas por um tempo para o painel poder atualizar sempre
        private static readonly TimeSpan ValidadeChecagem = TimeSpan.FromSeconds(30);
        private static readonly object Trava = new();
        private static (DateTime Em, ServicoStatusDto Resultado)? _kafka;
        private static (DateTime Em, ServicoStatusDto Resultado)? _armazenamento;

        private readonly IMonitoramentoRepository _repository;
        private readonly IConfiguration _config;
        private readonly IServiceProvider _servicos;
        private readonly IArmazenamentoArquivos _arquivos;
        private readonly MetricasRequisicoes _metricas;

        public MonitoramentoService(IMonitoramentoRepository repository, IConfiguration config, IServiceProvider servicos,
            IArmazenamentoArquivos arquivos, MetricasRequisicoes metricas)
        {
            _repository = repository;
            _config = config;
            _servicos = servicos;
            _arquivos = arquivos;
            _metricas = metricas;
        }

        // ===================== Tráfego e API =====================
        private static readonly Dictionary<string, (TimeSpan Janela, TimeSpan Passo)> Periodos = new()
        {
            ["1h"] = (TimeSpan.FromHours(1), TimeSpan.FromMinutes(5)),
            ["6h"] = (TimeSpan.FromHours(6), TimeSpan.FromMinutes(30)),
            ["24h"] = (TimeSpan.FromHours(24), TimeSpan.FromHours(1)),
        };

        public TrafegoDto ObterTrafego(string? periodo)
        {
            string chave = periodo != null && Periodos.ContainsKey(periodo) ? periodo : "1h";
            (TimeSpan janela, TimeSpan passo) = Periodos[chave];
            DateTime agora = DateTime.UtcNow;
            List<MetricasRequisicoes.Balde> baldes = _metricas.Consultar(agora - janela);

            var latencias = new int[MetricasRequisicoes.Faixas.Length];
            foreach (var b in baldes) for (int i = 0; i < latencias.Length; i++) latencias[i] += b.Latencias[i];
            int total = baldes.Sum(b => b.Total), erros5xx = baldes.Sum(b => b.Status5xx);

            // Série: soma os minutos de cada intervalo
            long ticksPasso = passo.Ticks;
            var fim = new DateTime(agora.Ticks - agora.Ticks % ticksPasso + ticksPasso, DateTimeKind.Utc);
            int pontos = (int)(janela.Ticks / ticksPasso);
            DateTime inicio = fim.AddTicks(-ticksPasso * pontos);
            var serie = Enumerable.Range(0, pontos).Select(i =>
            {
                DateTime de = inicio.AddTicks(ticksPasso * i), ate = de.AddTicks(ticksPasso);
                var noIntervalo = baldes.Where(b => MetricasRequisicoes.DoMinuto(b.Minuto) >= de && MetricasRequisicoes.DoMinuto(b.Minuto) < ate).ToList();
                var hist = new int[latencias.Length];
                foreach (var b in noIntervalo) for (int k = 0; k < hist.Length; k++) hist[k] += b.Latencias[k];
                return new PontoTrafegoDto
                {
                    Horario = de,
                    Requisicoes = noIntervalo.Sum(b => b.Total),
                    LatenciaP95Ms = MetricasRequisicoes.Percentil(hist, 0.95)
                };
            }).ToList();

            // Endpoints mais chamados
            var porEndpoint = new Dictionary<string, MetricasRequisicoes.MetricaEndpoint>();
            foreach (var b in baldes)
            {
                foreach (var (nome, m) in b.Endpoints)
                {
                    if (!porEndpoint.TryGetValue(nome, out var soma)) porEndpoint[nome] = soma = new MetricasRequisicoes.MetricaEndpoint();
                    soma.Requisicoes += m.Requisicoes;
                    soma.Erros5xx += m.Erros5xx;
                    for (int k = 0; k < soma.Latencias.Length; k++) soma.Latencias[k] += m.Latencias[k];
                }
            }

            return new TrafegoDto
            {
                Periodo = chave,
                Indicadores = new IndicadoresTrafegoDto
                {
                    TotalRequisicoes = total,
                    RpsPico = baldes.Count > 0 ? baldes.Max(b => b.PicoPorSegundo) : 0,
                    LatenciaP95Ms = MetricasRequisicoes.Percentil(latencias, 0.95),
                    TaxaErro5xx = total > 0 ? Math.Round((decimal)erros5xx / total, 4) : 0
                },
                Serie = serie,
                Distribuicao = new DistribuicaoStatusDto
                {
                    Sucesso2xx = baldes.Sum(b => b.Status2xx + b.Status3xx),
                    Cliente4xx = baldes.Sum(b => b.Status4xx),
                    Servidor5xx = erros5xx
                },
                Endpoints = porEndpoint
                    .OrderByDescending(e => e.Value.Requisicoes)
                    .Take(20)
                    .Select(e => new EndpointTrafegoDto
                    {
                        Endpoint = e.Key,
                        Requisicoes = e.Value.Requisicoes,
                        LatenciaP95Ms = MetricasRequisicoes.Percentil(e.Value.Latencias, 0.95),
                        Erros5xx = e.Value.Erros5xx
                    })
                    .ToList(),
                DadosDesde = baldes.Count > 0 ? MetricasRequisicoes.DoMinuto(baldes.Min(b => b.Minuto)) : null
            };
        }

        // ===================== Processamento =====================
        public ProcessamentoDto ObterProcessamento()
        {
            DateTime agora = DateTime.UtcNow;
            DateTime umaHora = agora.AddHours(-1);
            DateTime umDia = agora.AddDays(-1);

            var outboxPendentes = _repository.OutboxPendentes();
            var outboxPublicados = _repository.OutboxPublicadosDesde(umaHora);
            var roteirizacoes = _repository.RoteirizacoesDesde(umDia);
            var roteirizacoesAbertas = _repository.RoteirizacoesEmAberto();
            var webhooksPendentes = _repository.WebhooksPendentes();
            var webhooks = _repository.WebhooksDesde(umDia);
            var importacoesAbertas = _repository.ImportacoesEmAndamento();
            var importacoes = _repository.ImportacoesDesde(umDia);

            var filas = new List<FilaProcessamentoDto>();

            // Eventos de pedido e de rota (outbox → Kafka/consumidores)
            foreach ((string topico, string nome) in new[] { ("pedido", "Pedidos"), ("rota", "Rotas") })
            {
                var pendentes = outboxPendentes.Where(o => o.Topico == topico).Select(o => o.CriadoEm).ToList();
                var tempos = outboxPublicados.Where(o => o.Topico == topico).Select(o => o.PublicadoEm - o.CriadoEm).ToList();
                filas.Add(Fila(nome, pendentes, tempos, falhas: 0, agora));
            }

            // Roteirização: o tempo é o do cálculo (do início até concluir)
            filas.Add(Fila(
                "Roteirização",
                roteirizacoesAbertas,
                roteirizacoes.Where(r => r.IniciadaEm != null && r.ConcluidaEm >= umaHora).Select(r => r.ConcluidaEm!.Value - r.IniciadaEm!.Value).ToList(),
                roteirizacoes.Count(r => r.Falhou && (r.ConcluidaEm ?? r.CriadoEm) >= umDia),
                agora));

            // Webhooks: atraso conta pela próxima tentativa (quem está esperando o reenvio não está "parado")
            var webhookFila = Fila(
                "Webhooks",
                webhooksPendentes.Select(w => w.CriadoEm).ToList(),
                webhooks.Where(w => w.EntregueEm >= umaHora).Select(w => w.EntregueEm!.Value - w.CriadoEm).ToList(),
                webhooks.Count(w => w.Falhou),
                agora);
            DateTime? webhookAtrasado = webhooksPendentes.Where(w => w.ProximaTentativaEm < agora).Select(w => (DateTime?)w.ProximaTentativaEm).Min();
            webhookFila.MaisAntigaSegundos = webhookAtrasado.HasValue ? (int)(agora - webhookAtrasado.Value).TotalSeconds : null;
            webhookFila.Status = StatusFila(webhookFila);
            filas.Add(webhookFila);

            filas.Add(Fila(
                "Importações",
                importacoesAbertas,
                importacoes.Where(i => i.ConcluidaEm >= umaHora && !i.Falhou).Select(i => i.ConcluidaEm!.Value - i.CriadoEm).ToList(),
                importacoes.Count(i => i.Falhou),
                agora));

            // "DLQ": o que falhou de vez nas últimas 24 h e precisa de alguém olhar
            int comErro = filas.Sum(f => f.Falhas);
            filas.Add(new FilaProcessamentoDto
            {
                Nome = "Com erro (24 h)",
                Mensagens = comErro,
                Falhas = comErro,
                Status = comErro > 0 ? "Revisao" : "Normal"
            });

            var processadas = filas.Take(filas.Count - 1).ToList();
            var tempoGeral = outboxPublicados.Select(o => o.PublicadoEm - o.CriadoEm)
                .Concat(webhooks.Where(w => w.EntregueEm >= umaHora).Select(w => w.EntregueEm!.Value - w.CriadoEm))
                .ToList();

            return new ProcessamentoDto
            {
                Indicadores = new IndicadoresProcessamentoDto
                {
                    MensagensNaFila = processadas.Sum(f => f.Mensagens),
                    TempoMedioMs = tempoGeral.Count > 0 ? (int)tempoGeral.Average(t => t.TotalMilliseconds) : null,
                    MaisAntigaSegundos = processadas.Max(f => f.MaisAntigaSegundos),
                    Falhas = comErro
                },
                Filas = filas,
                Serie = Serie(agora, outboxPublicados, roteirizacoes, webhooks),
                AtualizadoEm = agora
            };
        }

        private static FilaProcessamentoDto Fila(string nome, List<DateTime> pendentes, List<TimeSpan> tempos, int falhas, DateTime agora)
        {
            var fila = new FilaProcessamentoDto
            {
                Nome = nome,
                Mensagens = pendentes.Count,
                TempoMedioMs = tempos.Count > 0 ? (int)tempos.Average(t => Math.Max(0, t.TotalMilliseconds)) : null,
                MaisAntigaSegundos = pendentes.Count > 0 ? (int)(agora - pendentes.Min()).TotalSeconds : null,
                Falhas = falhas
            };
            fila.Status = StatusFila(fila);
            return fila;
        }

        private static string StatusFila(FilaProcessamentoDto fila) =>
            fila.MaisAntigaSegundos > LimiteAtraso.TotalSeconds || fila.Falhas > 0 ? "Atencao" : "Normal";

        // Entradas e saídas das filas a cada 5 min, na última hora
        private List<PontoProcessamentoDto> Serie(
            DateTime agora,
            List<(string Topico, DateTime CriadoEm, DateTime PublicadoEm)> outboxPublicados,
            List<(DateTime CriadoEm, DateTime? IniciadaEm, DateTime? ConcluidaEm, bool Falhou, bool EmAberto)> roteirizacoes,
            List<(DateTime CriadoEm, DateTime? EntregueEm, bool Falhou)> webhooks)
        {
            long passo = IntervaloSerie.Ticks;
            var fim = new DateTime(agora.Ticks - agora.Ticks % passo + passo, DateTimeKind.Utc);
            DateTime inicio = fim.AddTicks(-passo * PontosSerie);

            var entradas = _repository.OutboxCriadosDesde(inicio)
                .Concat(roteirizacoes.Select(r => r.CriadoEm))
                .Concat(webhooks.Select(w => w.CriadoEm))
                .Where(d => d >= inicio)
                .ToList();
            var saidas = outboxPublicados.Select(o => o.PublicadoEm)
                .Concat(roteirizacoes.Where(r => r.ConcluidaEm != null).Select(r => r.ConcluidaEm!.Value))
                .Concat(webhooks.Where(w => w.EntregueEm != null).Select(w => w.EntregueEm!.Value))
                .Where(d => d >= inicio)
                .ToList();

            return Enumerable.Range(0, PontosSerie).Select(i =>
            {
                DateTime de = inicio.AddTicks(passo * i), ate = de.AddTicks(passo);
                return new PontoProcessamentoDto
                {
                    Horario = de,
                    Entradas = entradas.Count(d => d >= de && d < ate),
                    Processadas = saidas.Count(d => d >= de && d < ate)
                };
            }).ToList();
        }

        // ===================== Empresas que pedem atenção =====================
        // Regras: pagamento em atraso, uso caindo (7 dias contra os 7 anteriores), perto do limite do plano
        // e pico de requisições nas últimas 24 h. Uma linha por empresa, com o motivo mais grave.
        private static readonly System.Globalization.CultureInfo PtBr = new("pt-BR");
        private const int MinimoPedidosParaQueda = 10;
        private const int PicoRequisicoes24h = 50_000;

        public EmpresasAtencaoDto ObterEmpresasAtencao()
        {
            DateTime agora = DateTime.UtcNow;
            DateOnly hoje = DateOnly.FromDateTime(agora);
            var empresas = _repository.EmpresasAtivas();
            var assinaturas = _repository.AssinaturasVigentes().GroupBy(a => a.EmpresaId).ToDictionary(g => g.Key, g => g.First());
            var gratis = _repository.PlanoGratis();

            var semana = _repository.PedidosPorEmpresa(agora.AddDays(-7), agora);
            var semanaAnterior = _repository.PedidosPorEmpresa(agora.AddDays(-14), agora.AddDays(-7));
            DateTime inicioMes = InicioDoMesSaoPaulo(agora);
            var mes = _repository.PedidosPorEmpresa(inicioMes, agora);

            var requisicoes = new Dictionary<Guid, int>();
            foreach (var balde in _metricas.Consultar(agora.AddHours(-24)))
                foreach (var (empresa, total) in balde.Empresas)
                    requisicoes[empresa] = requisicoes.GetValueOrDefault(empresa) + total;

            var resultado = new List<EmpresaAtencaoDto>();
            foreach ((Guid id, string nome) in empresas)
            {
                bool temAssinatura = assinaturas.TryGetValue(id, out var assinatura);
                string plano = temAssinatura ? assinatura.Plano : gratis?.Nome ?? "Grátis";
                int? limite = temAssinatura ? assinatura.Limite : gratis?.Limite;
                var motivos = new List<(int Peso, string Motivo, string Indicador, string Saude)>();

                // 1. Pagamento em atraso (assinatura inadimplente)
                if (temAssinatura && assinatura.Status == 2)
                {
                    int dias = assinatura.Vencimento.HasValue ? Math.Max(0, hoje.DayNumber - assinatura.Vencimento.Value.DayNumber) : 0;
                    motivos.Add((100, "Pagamento em atraso", $"{dias} {(dias == 1 ? "dia" : "dias")} · {assinatura.Preco.ToString("C", PtBr)}", "Risco"));
                }

                // 2. Uso caindo
                int atual = semana.GetValueOrDefault(id), anterior = semanaAnterior.GetValueOrDefault(id);
                if (anterior >= MinimoPedidosParaQueda && atual < anterior * 0.5)
                {
                    int queda = (int)Math.Round(100.0 * (anterior - atual) / anterior);
                    motivos.Add((queda >= 80 ? 90 : 60, $"Uso caiu {queda}% em 7 dias", $"de {anterior} para {atual} pedidos", queda >= 80 ? "Risco" : "Atencao"));
                }

                // 3. Perto do limite do plano (90% ou mais dos pedidos do mês)
                int noMes = mes.GetValueOrDefault(id);
                if (limite is > 0 && noMes >= limite.Value * 0.9)
                {
                    bool estourou = noMes >= limite.Value;
                    motivos.Add((estourou ? 70 : 50, estourou ? "Limite do plano atingido" : "Perto do limite do plano",
                        $"{noMes} de {limite} pedidos no mês", "Atencao"));
                }

                // 4. Pico de requisições (token da loja ou chave de API)
                int req = requisicoes.GetValueOrDefault(id);
                if (req >= PicoRequisicoes24h)
                {
                    motivos.Add((40, "Pico de requisições", $"{(req / 1000.0).ToString("0.#", PtBr)} mil requisições em 24 h", "Atencao"));
                }

                if (motivos.Count == 0) continue;
                var ordenados = motivos.OrderByDescending(m => m.Peso).ToList();
                resultado.Add(new EmpresaAtencaoDto
                {
                    EmpresaId = id,
                    Nome = nome,
                    Plano = plano,
                    Motivo = ordenados[0].Motivo,
                    Indicador = ordenados[0].Indicador,
                    Saude = ordenados.Any(m => m.Saude == "Risco") ? "Risco" : "Atencao",
                    OutrosMotivos = ordenados.Skip(1).Select(m => m.Motivo).ToList()
                });
            }

            return new EmpresasAtencaoDto
            {
                TotalEmpresasAtivas = empresas.Count,
                ComAtencao = resultado.Count,
                SemProblemas = empresas.Count - resultado.Count,
                Itens = resultado
                    .OrderByDescending(e => e.Saude == "Risco")
                    .ThenByDescending(e => e.OutrosMotivos.Count)
                    .ThenBy(e => e.Nome)
                    .ToList()
            };
        }

        private static DateTime InicioDoMesSaoPaulo(DateTime agoraUtc)
        {
            TimeZoneInfo fuso = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(agoraUtc, fuso);
            return TimeZoneInfo.ConvertTimeToUtc(new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Unspecified), fuso);
        }

        private static DateTime InicioDoDiaSaoPaulo(DateTime agoraUtc)
        {
            TimeZoneInfo fuso = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(agoraUtc, fuso);
            return TimeZoneInfo.ConvertTimeToUtc(local.Date, fuso);
        }

        // ===================== Empresas (lista completa e KPIs) =====================
        // Junta numa linha por empresa: plano/assinatura, pedidos (hoje, mês, total), uso do limite e requisições 24 h.
        private List<EmpresaBackofficeDto> MontarEmpresas(DateTime agora)
        {
            DateTime inicioMes = InicioDoMesSaoPaulo(agora);
            DateTime inicioDia = InicioDoDiaSaoPaulo(agora);

            var assinaturas = _repository.AssinaturasVigentesComPlano().GroupBy(a => a.EmpresaId).ToDictionary(g => g.Key, g => g.First());
            var gratis = _repository.PlanoGratis();
            var hoje = _repository.PedidosPorEmpresa(inicioDia, agora.AddMinutes(1));
            var mes = _repository.PedidosPorEmpresa(inicioMes, agora.AddMinutes(1));
            var totais = _repository.PedidosTotaisPorEmpresa();

            var requisicoes = new Dictionary<Guid, int>();
            foreach (var balde in _metricas.Consultar(agora.AddHours(-24)))
                foreach (var (empresa, total) in balde.Empresas)
                    requisicoes[empresa] = requisicoes.GetValueOrDefault(empresa) + total;

            return _repository.TodasEmpresas().Select(e =>
            {
                bool temAssinatura = assinaturas.TryGetValue(e.Id, out var a);
                int? limite = temAssinatura ? a!.Limite : gratis?.Limite;
                int noMes = mes.GetValueOrDefault(e.Id);
                bool temPedidos = totais.TryGetValue(e.Id, out var total);

                return new EmpresaBackofficeDto
                {
                    Id = e.Id,
                    NomeFantasia = e.NomeFantasia,
                    RazaoSocial = e.RazaoSocial,
                    Cnpj = e.Cnpj,
                    Email = e.Email,
                    Cidade = e.Cidade,
                    Uf = e.Uf,
                    Status = ((StatusEmpresa)e.Status).ToString(),
                    CriadoEm = e.CriadoEm,
                    Plano = temAssinatura ? a!.Plano : gratis?.Nome ?? "Demo",
                    PlanoCodigo = temAssinatura ? a!.Codigo : null,
                    PrecoMensal = temAssinatura ? a!.Preco : 0,
                    SobConsulta = temAssinatura && a!.SobConsulta,
                    LimitePedidosMes = limite,
                    AssinaturaStatus = !temAssinatura ? "SemAssinatura" : a!.Status == 2 ? "Inadimplente" : "Ativa",
                    ProximoVencimento = temAssinatura ? a!.Vencimento : null,
                    PedidosHoje = hoje.GetValueOrDefault(e.Id),
                    PedidosMes = noMes,
                    PedidosTotal = temPedidos ? total.Total : 0,
                    UsoPlanoPercentual = limite is > 0 ? (int)Math.Round(100.0 * noMes / limite.Value) : null,
                    Requisicoes24h = requisicoes.GetValueOrDefault(e.Id),
                    UltimoPedidoEm = temPedidos ? total.Ultimo : null
                };
            }).ToList();
        }

        public ListaPaginadaDto<EmpresaBackofficeDto> ListarEmpresas(FiltroEmpresasBackofficeDto filtro)
        {
            IEnumerable<EmpresaBackofficeDto> lista = MontarEmpresas(DateTime.UtcNow);

            if (!string.IsNullOrWhiteSpace(filtro.Busca))
            {
                string termo = filtro.Busca.Trim();
                string digitos = new string(termo.Where(char.IsLetterOrDigit).ToArray());
                lista = lista.Where(e =>
                    e.NomeFantasia.Contains(termo, StringComparison.OrdinalIgnoreCase)
                    || e.RazaoSocial.Contains(termo, StringComparison.OrdinalIgnoreCase)
                    || e.Email.Contains(termo, StringComparison.OrdinalIgnoreCase)
                    || (digitos.Length >= 3 && e.Cnpj.Contains(digitos, StringComparison.OrdinalIgnoreCase)));
            }
            if (!string.IsNullOrWhiteSpace(filtro.Status))
            {
                lista = lista.Where(e => e.Status.Equals(filtro.Status.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(filtro.Plano))
            {
                lista = lista.Where(e => string.Equals(e.PlanoCodigo, filtro.Plano.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            lista = (filtro.Ordem ?? "pedidos").Trim().ToLowerInvariant() switch
            {
                "nome" => lista.OrderBy(e => e.NomeFantasia, StringComparer.OrdinalIgnoreCase),
                "recentes" => lista.OrderByDescending(e => e.CriadoEm),
                "uso" => lista.OrderByDescending(e => e.UsoPlanoPercentual ?? -1).ThenByDescending(e => e.PedidosMes),
                "requisicoes" => lista.OrderByDescending(e => e.Requisicoes24h),
                _ => lista.OrderByDescending(e => e.PedidosMes).ThenBy(e => e.NomeFantasia, StringComparer.OrdinalIgnoreCase)
            };

            var filtradas = lista.ToList();
            int pagina = Math.Max(1, filtro.Pagina);
            int tamanho = Math.Clamp(filtro.TamanhoPagina, 1, 100);
            return new ListaPaginadaDto<EmpresaBackofficeDto>
            {
                Itens = filtradas.Skip((pagina - 1) * tamanho).Take(tamanho).ToList(),
                Total = filtradas.Count,
                Pagina = pagina,
                TamanhoPagina = tamanho
            };
        }

        public ResumoEmpresasBackofficeDto ObterResumoEmpresas()
        {
            DateTime agora = DateTime.UtcNow;
            DateTime inicioMes = InicioDoMesSaoPaulo(agora);
            var empresas = MontarEmpresas(agora);

            return new ResumoEmpresasBackofficeDto
            {
                TotalEmpresas = empresas.Count,
                Ativas = empresas.Count(e => e.Status == nameof(StatusEmpresa.Ativa)),
                Suspensas = empresas.Count(e => e.Status == nameof(StatusEmpresa.Suspensa)),
                Canceladas = empresas.Count(e => e.Status == nameof(StatusEmpresa.Cancelada)),
                NovasNoMes = empresas.Count(e => e.CriadoEm >= inicioMes),
                Inadimplentes = empresas.Count(e => e.AssinaturaStatus == "Inadimplente"),
                PedidosHoje = empresas.Sum(e => e.PedidosHoje),
                PedidosMes = empresas.Sum(e => e.PedidosMes),
                PedidosTotal = empresas.Sum(e => e.PedidosTotal),
                Requisicoes24h = empresas.Sum(e => e.Requisicoes24h),
                ReceitaMensalEstimada = empresas
                    .Where(e => e.Status == nameof(StatusEmpresa.Ativa) && e.AssinaturaStatus == "Ativa" && !e.SobConsulta)
                    .Sum(e => e.PrecoMensal),
                PorPlano = empresas
                    .Where(e => e.Status == nameof(StatusEmpresa.Ativa))
                    .GroupBy(e => (e.Plano, e.PlanoCodigo))
                    .Select(g => new EmpresasPorPlanoDto { Plano = g.Key.Plano, Codigo = g.Key.PlanoCodigo, Empresas = g.Count() })
                    .OrderByDescending(p => p.Empresas)
                    .ToList()
            };
        }

        // ===================== Status dos serviços =====================
        public StatusServicosDto ObterServicos()
        {
            var lista = new List<ServicoStatusDto>
            {
                ChecarApi(),
                ChecarBanco(),
                ChecarRedis(),
                ChecarKafka()
            };

            // Workers: avaliados pelo atraso das filas que eles esvaziam
            ProcessamentoDto processamento = ObterProcessamento();
            string StatusDe(string nomeFila) =>
                processamento.Filas.FirstOrDefault(f => f.Nome == nomeFila) is { } f && f.MaisAntigaSegundos > LimiteAtraso.TotalSeconds ? "Degradado" : "Online";
            string? Atraso(string nomeFila) =>
                processamento.Filas.FirstOrDefault(f => f.Nome == nomeFila) is { MaisAntigaSegundos: > 0 } f ? $"mais antiga há {f.MaisAntigaSegundos} s" : null;

            string eventos = new[] { StatusDe("Pedidos"), StatusDe("Rotas") }.Contains("Degradado") ? "Degradado" : "Online";
            lista.Add(new() { Servico = "Fila de eventos (outbox)", Status = eventos, Detalhe = Atraso("Pedidos") ?? Atraso("Rotas") });
            lista.Add(new() { Servico = "Workers de roteirização", Status = StatusDe("Roteirização"), Detalhe = Atraso("Roteirização") });
            lista.Add(new() { Servico = "Webhooks", Status = StatusDe("Webhooks"), Detalhe = Atraso("Webhooks") });
            lista.Add(ChecarNotificacoes());
            lista.Add(new()
            {
                Servico = "Rastreamento (tempo real)",
                Status = lista.First(s => s.Servico == "Redis").Status == "Offline" ? "Degradado" : "Online",
                Detalhe = "SignalR + posições no " + (string.IsNullOrWhiteSpace(_config.GetConnectionString("Redis")) ? "memória" : "Redis")
            });
            lista.Add(ChecarArmazenamento());

            return new StatusServicosDto { Servicos = lista, AtualizadoEm = DateTime.UtcNow };
        }

        // Se esta resposta saiu, a API está de pé; degradada se os últimos 5 min tiveram p95 alto ou muitos 5xx
        private ServicoStatusDto ChecarApi()
        {
            TrafegoDto recente = ObterTrafego("1h");
            var ultimos = _metricas.Consultar(DateTime.UtcNow.AddMinutes(-5));
            var hist = new int[MetricasRequisicoes.Faixas.Length];
            foreach (var b in ultimos) for (int i = 0; i < hist.Length; i++) hist[i] += b.Latencias[i];
            int? p95 = MetricasRequisicoes.Percentil(hist, 0.95);
            int total = ultimos.Sum(b => b.Total), erros = ultimos.Sum(b => b.Status5xx);
            bool lenta = p95 > LimiteP95Ms, comErros = total >= 20 && erros > total * 0.05;
            return new ServicoStatusDto
            {
                Servico = "API / Backend",
                Status = lenta || comErros ? "Degradado" : "Online",
                LatenciaMs = p95,
                Detalhe = lenta ? $"p95 de {p95} ms nos últimos 5 min" : comErros ? $"{erros} erros 5xx nos últimos 5 min" : $"{recente.Indicadores.TotalRequisicoes} requisições na última hora"
            };
        }

        private ServicoStatusDto ChecarBanco()
        {
            var relogio = Stopwatch.StartNew();
            bool ok;
            try { ok = _repository.BancoResponde(); }
            catch { ok = false; }
            int ms = (int)relogio.ElapsedMilliseconds;
            return new ServicoStatusDto
            {
                Servico = "Banco de dados",
                Status = !ok ? "Offline" : ms > 500 ? "Degradado" : "Online",
                LatenciaMs = ms
            };
        }

        private ServicoStatusDto ChecarRedis()
        {
            if (string.IsNullOrWhiteSpace(_config.GetConnectionString("Redis")))
            {
                return new ServicoStatusDto { Servico = "Redis", Status = "Desligado", Detalhe = "sem ConnectionStrings:Redis (usa a memória)" };
            }
            try
            {
                IConnectionMultiplexer redis = _servicos.GetRequiredService<IConnectionMultiplexer>();
                if (!redis.IsConnected) return new ServicoStatusDto { Servico = "Redis", Status = "Offline", Detalhe = "sem conexão" };
                TimeSpan ping = redis.GetDatabase().Ping();
                return new ServicoStatusDto
                {
                    Servico = "Redis",
                    Status = ping.TotalMilliseconds > 200 ? "Degradado" : "Online",
                    LatenciaMs = (int)ping.TotalMilliseconds
                };
            }
            catch (Exception ex) when (ex is RedisException or InvalidOperationException or TimeoutException)
            {
                return new ServicoStatusDto { Servico = "Redis", Status = "Offline", Detalhe = ex.Message };
            }
        }

        private ServicoStatusDto ChecarKafka()
        {
            if (!ConfiguracaoKafka.Ligado(_config))
            {
                return new ServicoStatusDto { Servico = "Kafka", Status = "Desligado", Detalhe = "eventos entregues pelo publicador interno" };
            }
            lock (Trava)
            {
                if (_kafka is { } guardado && DateTime.UtcNow - guardado.Em < ValidadeChecagem) return guardado.Resultado;
            }

            ServicoStatusDto resultado;
            var relogio = Stopwatch.StartNew();
            try
            {
                using IAdminClient admin = new AdminClientBuilder(ConfiguracaoKafka.Cliente(_config)).Build();
                Metadata metadados = admin.GetMetadata(TimeSpan.FromSeconds(3));
                List<string> faltando = ConfiguracaoKafka.NomesTopicos(_config)
                    .Where(t => !metadados.Topics.Any(m => m.Topic == t && m.Error.Code == ErrorCode.NoError))
                    .ToList();
                resultado = new ServicoStatusDto
                {
                    Servico = "Kafka",
                    Status = faltando.Count == 0 ? "Online" : "Degradado",
                    Detalhe = faltando.Count == 0 ? null : "faltam os tópicos: " + string.Join(", ", faltando),
                    LatenciaMs = (int)relogio.ElapsedMilliseconds
                };
            }
            catch (Exception ex) when (ex is KafkaException or InvalidOperationException)
            {
                resultado = new ServicoStatusDto { Servico = "Kafka", Status = "Offline", Detalhe = ex.Message };
            }

            lock (Trava) _kafka = (DateTime.UtcNow, resultado);
            return resultado;
        }

        // E-mail e SMS: em modo console (sem SMTP/Twilio) as mensagens não saem de verdade
        private ServicoStatusDto ChecarNotificacoes()
        {
            bool smtp = !string.IsNullOrWhiteSpace(_config["Email:Usuario"]);
            bool twilio = !string.IsNullOrWhiteSpace(_config["Twilio:AccountSid"]);
            return new ServicoStatusDto
            {
                Servico = "Notificações (e-mail e SMS)",
                Status = smtp && twilio ? "Online" : "Degradado",
                Detalhe = $"e-mail: {(smtp ? "SMTP" : "só no console")} · SMS: {(twilio ? "Twilio" : "só no console")}"
            };
        }

        // Grava e apaga um arquivinho para conferir que o disco aceita escrita
        private ServicoStatusDto ChecarArmazenamento()
        {
            lock (Trava)
            {
                if (_armazenamento is { } guardado && DateTime.UtcNow - guardado.Em < ValidadeChecagem) return guardado.Resultado;
            }

            ServicoStatusDto resultado;
            try
            {
                using var conteudo = new MemoryStream(new byte[] { 1 });
                // A extensão vai sem ponto e precisa ser uma das aceitas pelo armazenamento
                string chave = _arquivos.Salvar(conteudo, "saude", "png");
                _arquivos.Remover(chave);
                resultado = new ServicoStatusDto { Servico = "Armazenamento", Status = "Online" };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                resultado = new ServicoStatusDto { Servico = "Armazenamento", Status = "Offline", Detalhe = ex.Message };
            }

            lock (Trava) _armazenamento = (DateTime.UtcNow, resultado);
            return resultado;
        }
    }
}
