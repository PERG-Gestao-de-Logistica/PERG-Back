using Perg.Api.Applications.Monitoramento;
using Perg.Api.Domains;
using Perg.Api.Domains.Enums;
using Perg.Api.DTOs.BackofficeDto;
using Perg.Api.Exceptions;
using Perg.Api.Interfaces;

namespace Perg.Api.Applications.Services
{
    // Alertas do backoffice: regras avaliadas a cada minuto (AvaliadorAlertas) e ações da equipe no painel
    public class AlertaService
    {
        private readonly IAlertaRepository _repository;
        private readonly IBackofficeRepository _backoffice;
        private readonly MonitoramentoService _monitoramento;
        private readonly IMonitoramentoRepository _filas;
        private readonly MetricasRequisicoes _metricas;

        public AlertaService(IAlertaRepository repository, IBackofficeRepository backoffice, MonitoramentoService monitoramento,
            IMonitoramentoRepository filas, MetricasRequisicoes metricas)
        {
            _repository = repository;
            _backoffice = backoffice;
            _monitoramento = monitoramento;
            _filas = filas;
            _metricas = metricas;
        }

        // ===================== Consultas e ações do painel =====================
        public ListaAlertasDto Listar(string? situacao, int? limite)
        {
            bool? resolvidos = situacao?.ToLowerInvariant() switch
            {
                "resolvidos" => true,
                "todos" => null,
                _ => false // padrão: abertos
            };
            Dictionary<Guid, string> admins = _backoffice.NomesAdministradores();
            List<Alerta> abertos = _repository.Listar(false, 500);

            return new ListaAlertasDto
            {
                Contagem = new ContagemAlertasDto
                {
                    Abertos = abertos.Count,
                    Criticos = abertos.Count(a => a.Severidade == SeveridadeAlerta.Critico),
                    Altos = abertos.Count(a => a.Severidade == SeveridadeAlerta.Alto),
                    Medios = abertos.Count(a => a.Severidade == SeveridadeAlerta.Medio),
                    Baixos = abertos.Count(a => a.Severidade == SeveridadeAlerta.Baixo)
                },
                Itens = _repository.Listar(resolvidos, Math.Clamp(limite ?? 50, 1, 200))
                    .Select(a => PreencherResumo(new AlertaResumoDto(), a, admins))
                    .ToList()
            };
        }

        public AlertaDetalheDto Obter(Guid id)
        {
            Alerta alerta = _repository.Obter(id) ?? throw new DomainException("Alerta não encontrado.");
            return ParaDetalhe(alerta);
        }

        public AlertaDetalheDto AtualizarStatus(Guid id, AtualizarStatusAlertaDto dto, Guid administradorId)
        {
            Alerta alerta = _repository.Obter(id) ?? throw new DomainException("Alerta não encontrado.");
            if (!Enum.TryParse(dto.Status, true, out StatusAlerta novo) || !Enum.IsDefined(novo))
            {
                throw new DomainException("Status inválido. Use Aberto, Investigando, Mitigando ou Resolvido.");
            }
            if (novo == alerta.Status) throw new DomainException($"O alerta já está como {NomeStatus(novo)}.");

            DateTime agora = DateTime.UtcNow;
            alerta.Status = novo;
            alerta.ResolvidoEm = novo == StatusAlerta.Resolvido ? agora : null;
            alerta.AtualizadoEm = agora;
            string comentario = (dto.Comentario ?? string.Empty).Trim();
            Evento(alerta, $"Status alterado para {NomeStatus(novo)}" + (comentario.Length > 0 ? $": {Limitar(comentario)}" : "."), administradorId);
            _repository.Salvar();
            return ParaDetalhe(alerta);
        }

        public AlertaDetalheDto Atribuir(Guid id, AtribuirAlertaDto dto, Guid administradorId)
        {
            Alerta alerta = _repository.Obter(id) ?? throw new DomainException("Alerta não encontrado.");
            string texto;
            if (dto.AdministradorId is { } responsavelId)
            {
                Administrador responsavel = _backoffice.ObterAdministrador(responsavelId) ?? throw new DomainException("Administrador não encontrado.");
                if (!responsavel.Ativo) throw new DomainException("Esse administrador está desativado.");
                alerta.AtribuidoA = responsavelId;
                texto = $"Atribuído a {responsavel.Nome}.";
            }
            else
            {
                alerta.AtribuidoA = null;
                texto = "Atribuição removida.";
            }
            alerta.AtualizadoEm = DateTime.UtcNow;
            Evento(alerta, texto, administradorId);
            _repository.Salvar();
            return ParaDetalhe(alerta);
        }

        public AlertaDetalheDto Comentar(Guid id, ComentarioAlertaDto dto, Guid administradorId)
        {
            Alerta alerta = _repository.Obter(id) ?? throw new DomainException("Alerta não encontrado.");
            string texto = (dto.Texto ?? string.Empty).Trim();
            if (texto.Length < 2) throw new DomainException("Escreva o comentário.");
            alerta.AtualizadoEm = DateTime.UtcNow;
            Evento(alerta, Limitar(texto), administradorId);
            _repository.Salvar();
            return ParaDetalhe(alerta);
        }

        // ===================== Regras (rodam a cada minuto) =====================
        private record Condicao(string Chave, SeveridadeAlerta Severidade, string Titulo, string Descricao, string Origem, int? EmpresasAfetadas);

        private const string PrefixoTeste = "teste_";

        public void Avaliar()
        {
            List<Condicao> condicoes = CondicoesAtuais();
            DateTime agora = DateTime.UtcNow;
            List<Alerta> abertos = _repository.ListarAbertos();

            foreach (Condicao c in condicoes)
            {
                Alerta? alerta = abertos.FirstOrDefault(a => a.Chave == c.Chave);
                if (alerta == null)
                {
                    alerta = new Alerta
                    {
                        Id = Guid.CreateVersion7(),
                        Chave = c.Chave,
                        Severidade = c.Severidade,
                        Titulo = c.Titulo,
                        Descricao = c.Descricao,
                        Origem = c.Origem,
                        Status = StatusAlerta.Aberto,
                        EmpresasAfetadas = c.EmpresasAfetadas,
                        CriadoEm = agora,
                        AtualizadoEm = agora
                    };
                    _repository.Adicionar(alerta);
                    Evento(alerta, $"Alerta aberto: {c.Descricao}", null);
                    continue;
                }

                if (alerta.Severidade != c.Severidade)
                {
                    Evento(alerta, $"Severidade mudou de {NomeSeveridade(alerta.Severidade)} para {NomeSeveridade(c.Severidade)}: {c.Descricao}", null);
                    alerta.Severidade = c.Severidade;
                    alerta.Titulo = c.Titulo;
                }
                alerta.Descricao = c.Descricao;
                alerta.EmpresasAfetadas = c.EmpresasAfetadas;
                alerta.AtualizadoEm = agora;
            }

            // A condição sumiu: resolve sozinho. Alertas de teste (chave "teste_...", criados direto no banco)
            // não vêm de nenhuma regra, então só saem quando alguém resolve pela tela.
            foreach (Alerta alerta in abertos.Where(a => !a.Chave.StartsWith(PrefixoTeste) && condicoes.All(c => c.Chave != a.Chave)))
            {
                alerta.Status = StatusAlerta.Resolvido;
                alerta.ResolvidoEm = agora;
                alerta.AtualizadoEm = agora;
                Evento(alerta, "Normalizou: resolvido automaticamente.", null);
            }

            _repository.Salvar();
        }

        private List<Condicao> CondicoesAtuais()
        {
            var condicoes = new List<Condicao>();
            DateTime agora = DateTime.UtcNow;

            // API: últimos 5 minutos
            var ultimos = _metricas.Consultar(agora.AddMinutes(-5));
            int total = ultimos.Sum(b => b.Total), erros = ultimos.Sum(b => b.Status5xx);
            var hist = new int[MetricasRequisicoes.Faixas.Length];
            foreach (var b in ultimos) for (int i = 0; i < hist.Length; i++) hist[i] += b.Latencias[i];
            int? p95 = MetricasRequisicoes.Percentil(hist, 0.95);
            int empresasAtivas = ultimos.SelectMany(b => b.Empresas.Keys).Distinct().Count();
            if (total >= 20 && p95 > MonitoramentoService.LimiteP95Ms)
            {
                condicoes.Add(new Condicao("api_latencia", p95 >= 2000 ? SeveridadeAlerta.Critico : SeveridadeAlerta.Alto,
                    $"Latência p95 acima de {MonitoramentoService.LimiteP95Ms} ms", $"p95 de {p95} ms nos últimos 5 minutos ({total} requisições).",
                    "API", empresasAtivas));
            }
            if (total >= 20 && erros > total * 0.05)
            {
                condicoes.Add(new Condicao("api_erros_5xx", erros > total * 0.2 ? SeveridadeAlerta.Critico : SeveridadeAlerta.Alto,
                    "Taxa de erros 5xx alta", $"{erros} de {total} requisições com erro 5xx nos últimos 5 minutos.", "API", empresasAtivas));
            }

            // Filas internas
            ProcessamentoDto processamento = _monitoramento.ObterProcessamento();
            FilaProcessamentoDto? Fila(string nome) => processamento.Filas.FirstOrDefault(f => f.Nome == nome);

            int? eventosParados = new[] { Fila("Pedidos")?.MaisAntigaSegundos, Fila("Rotas")?.MaisAntigaSegundos }.Max();
            if (eventosParados > 300)
            {
                condicoes.Add(new Condicao("fila_eventos", eventosParados > 1800 ? SeveridadeAlerta.Critico : SeveridadeAlerta.Alto,
                    "Fila de eventos acumulando", $"Evento mais antigo esperando há {Minutos(eventosParados.Value)}. Avisos e webhooks atrasados.",
                    "Fila de eventos", null));
            }

            if (Fila("Roteirização") is { MaisAntigaSegundos: > 600 } roteirizacao)
            {
                condicoes.Add(new Condicao("roteirizacao_travada", SeveridadeAlerta.Alto, "Roteirização travada",
                    $"{roteirizacao.Mensagens} roteirização(ões) em aberto; a mais antiga há {Minutos(roteirizacao.MaisAntigaSegundos!.Value)}.",
                    "Workers de roteirização", roteirizacao.Mensagens));
            }

            if (Fila("Webhooks") is { Falhas: >= 10 } webhooks)
            {
                int empresas = _filas.EmpresasComWebhookFalhando(agora.AddDays(-1)).Count;
                condicoes.Add(new Condicao("webhooks_falhando", SeveridadeAlerta.Medio, "Webhooks falhando",
                    $"{webhooks.Falhas} envios desistidos nas últimas 24 h.", "Webhooks", empresas));
            }

            if (Fila("Importações") is { Falhas: > 0 } importacoes)
            {
                condicoes.Add(new Condicao("importacoes_falhando", SeveridadeAlerta.Baixo, "Importações de planilha com falha",
                    $"{importacoes.Falhas} importação(ões) falharam nas últimas 24 h.", "Importações", null));
            }

            // Serviços
            foreach (ServicoStatusDto servico in _monitoramento.ObterServicos().Servicos)
            {
                if (servico.Status == "Offline")
                {
                    SeveridadeAlerta severidade = servico.Servico is "Banco de dados" or "Kafka" ? SeveridadeAlerta.Critico : SeveridadeAlerta.Alto;
                    condicoes.Add(new Condicao($"servico_{Chave(servico.Servico)}", severidade, $"{servico.Servico} fora do ar",
                        servico.Detalhe ?? "Sem resposta.", servico.Servico, null));
                }
                else if (servico.Status == "Degradado" && servico.Servico is "Banco de dados" or "Redis" or "Kafka")
                {
                    condicoes.Add(new Condicao($"servico_{Chave(servico.Servico)}", SeveridadeAlerta.Medio, $"{servico.Servico} lento",
                        servico.Detalhe ?? (servico.LatenciaMs.HasValue ? $"Respondendo em {servico.LatenciaMs} ms." : "Respostas lentas."),
                        servico.Servico, null));
                }
            }

            // A mesma chave pode aparecer duas vezes (ex.: serviço offline e fila parada): fica a mais grave
            return condicoes.GroupBy(c => c.Chave).Select(g => g.OrderBy(c => c.Severidade).First()).ToList();
        }

        // ===================== Auxiliares =====================
        private void Evento(Alerta alerta, string descricao, Guid? administradorId)
        {
            var evento = new AlertaEvento
            {
                Id = Guid.CreateVersion7(),
                AlertaId = alerta.Id,
                Descricao = descricao,
                AdministradorId = administradorId,
                OcorridoEm = DateTime.UtcNow
            };
            alerta.Eventos.Add(evento);
            _repository.AdicionarEvento(evento);
        }

        private AlertaDetalheDto ParaDetalhe(Alerta alerta)
        {
            Dictionary<Guid, string> admins = _backoffice.NomesAdministradores();
            AlertaDetalheDto dto = PreencherResumo(new AlertaDetalheDto(), alerta, admins);
            dto.Descricao = alerta.Descricao;
            dto.Eventos = alerta.Eventos.OrderBy(e => e.OcorridoEm).Select(e => new EventoAlertaDto
            {
                OcorridoEm = e.OcorridoEm,
                Descricao = e.Descricao,
                Autor = e.AdministradorId.HasValue && admins.TryGetValue(e.AdministradorId.Value, out string? nome) ? nome : "Sistema"
            }).ToList();
            return dto;
        }

        private static T PreencherResumo<T>(T dto, Alerta a, Dictionary<Guid, string> admins) where T : AlertaResumoDto
        {
            dto.Id = a.Id;
            dto.Severidade = a.Severidade.ToString();
            dto.Titulo = a.Titulo;
            dto.Origem = a.Origem;
            dto.Status = a.Status.ToString();
            dto.EmpresasAfetadas = a.EmpresasAfetadas;
            dto.AtribuidoAId = a.AtribuidoA;
            dto.AtribuidoA = a.AtribuidoA.HasValue && admins.TryGetValue(a.AtribuidoA.Value, out string? nome) ? nome : null;
            dto.CriadoEm = a.CriadoEm;
            dto.AtualizadoEm = a.AtualizadoEm;
            dto.ResolvidoEm = a.ResolvidoEm;
            return dto;
        }

        private static string NomeStatus(StatusAlerta s) => s switch
        {
            StatusAlerta.Aberto => "Aberto",
            StatusAlerta.Investigando => "Investigando",
            StatusAlerta.Mitigando => "Mitigando",
            _ => "Resolvido"
        };

        private static string NomeSeveridade(SeveridadeAlerta s) => s switch
        {
            SeveridadeAlerta.Critico => "Crítico",
            SeveridadeAlerta.Alto => "Alto",
            SeveridadeAlerta.Medio => "Médio",
            _ => "Baixo"
        };

        private static string Minutos(int segundos) => segundos < 120 ? $"{segundos} s" : $"{segundos / 60} min";

        private static string Chave(string nome) =>
            new string(nome.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
                .Where(c => char.IsLetterOrDigit(c) && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                .ToArray());

        private static string Limitar(string texto) => texto.Length > 500 ? texto[..500] : texto;
    }
}
