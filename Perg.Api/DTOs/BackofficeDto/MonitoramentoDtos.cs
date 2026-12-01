namespace Perg.Api.DTOs.BackofficeDto
{
    // ===== Processamento (GET /api/backoffice/processamento) =====
    public class IndicadoresProcessamentoDto
    {
        public int MensagensNaFila { get; set; }
        public int? TempoMedioMs { get; set; }          // da entrada até sair da fila, na última hora
        public int? MaisAntigaSegundos { get; set; }    // há quanto tempo a mais antiga espera
        public int Falhas { get; set; }                 // nas últimas 24 h
    }

    public class FilaProcessamentoDto
    {
        public string Nome { get; set; } = string.Empty;
        public int Mensagens { get; set; }
        public int? TempoMedioMs { get; set; }
        public int? MaisAntigaSegundos { get; set; }
        public int Falhas { get; set; }
        public string Status { get; set; } = "Normal";  // Normal | Atencao | Revisao
    }

    public class PontoProcessamentoDto
    {
        public DateTime Horario { get; set; }           // início do intervalo de 5 min (UTC)
        public int Entradas { get; set; }               // o que entrou nas filas
        public int Processadas { get; set; }            // o que saiu
    }

    public class ProcessamentoDto
    {
        public IndicadoresProcessamentoDto Indicadores { get; set; } = new();
        public List<FilaProcessamentoDto> Filas { get; set; } = new();
        public List<PontoProcessamentoDto> Serie { get; set; } = new();
        public DateTime AtualizadoEm { get; set; }
    }

    // ===== Status dos serviços (GET /api/backoffice/servicos) =====
    public class ServicoStatusDto
    {
        public string Servico { get; set; } = string.Empty;
        public string Status { get; set; } = "Online";  // Online | Degradado | Offline | Desligado
        public string? Detalhe { get; set; }
        public int? LatenciaMs { get; set; }
    }

    public class StatusServicosDto
    {
        public List<ServicoStatusDto> Servicos { get; set; } = new();
        public DateTime AtualizadoEm { get; set; }
    }
}

namespace Perg.Api.DTOs.BackofficeDto
{
    // ===== Tráfego e API (GET /api/backoffice/trafego?periodo=1h|6h|24h) =====
    public class IndicadoresTrafegoDto
    {
        public int TotalRequisicoes { get; set; }
        public int RpsPico { get; set; }            // maior número de requisições num mesmo segundo
        public int? LatenciaP95Ms { get; set; }
        public decimal TaxaErro5xx { get; set; }    // 0 a 1
    }

    public class PontoTrafegoDto
    {
        public DateTime Horario { get; set; }       // início do intervalo (UTC)
        public int Requisicoes { get; set; }
        public int? LatenciaP95Ms { get; set; }
    }

    public class DistribuicaoStatusDto
    {
        public int Sucesso2xx { get; set; }         // 2xx e 3xx
        public int Cliente4xx { get; set; }
        public int Servidor5xx { get; set; }
    }

    public class EndpointTrafegoDto
    {
        public string Endpoint { get; set; } = string.Empty;   // ex.: "GET /api/Pedidos/{id}"
        public int Requisicoes { get; set; }
        public int? LatenciaP95Ms { get; set; }
        public int Erros5xx { get; set; }
    }

    public class TrafegoDto
    {
        public string Periodo { get; set; } = "1h";
        public IndicadoresTrafegoDto Indicadores { get; set; } = new();
        public List<PontoTrafegoDto> Serie { get; set; } = new();
        public DistribuicaoStatusDto Distribuicao { get; set; } = new();
        public List<EndpointTrafegoDto> Endpoints { get; set; } = new();
        // Métricas contam desde que a API subiu (ou das últimas 24 h salvas no Redis)
        public DateTime? DadosDesde { get; set; }
    }
}

namespace Perg.Api.DTOs.BackofficeDto
{
    // ===== Empresas que pedem atenção (GET /api/backoffice/empresas/atencao) =====
    public class EmpresaAtencaoDto
    {
        public Guid EmpresaId { get; set; }
        public string Nome { get; set; } = string.Empty;
        public string Plano { get; set; } = string.Empty;
        public string Motivo { get; set; } = string.Empty;       // ex.: "Pagamento em atraso"
        public string Indicador { get; set; } = string.Empty;    // ex.: "12 dias · R$ 149,90"
        public string Saude { get; set; } = "Atencao";           // Risco | Atencao
        public List<string> OutrosMotivos { get; set; } = new();
    }

    // ===== Alertas (GET /api/backoffice/alertas) =====
    public class ContagemAlertasDto
    {
        public int Abertos { get; set; }
        public int Criticos { get; set; }
        public int Altos { get; set; }
        public int Medios { get; set; }
        public int Baixos { get; set; }
    }

    public class AlertaResumoDto
    {
        public Guid Id { get; set; }
        public string Severidade { get; set; } = string.Empty;   // Critico | Alto | Medio | Baixo
        public string Titulo { get; set; } = string.Empty;
        public string Origem { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;       // Aberto | Investigando | Mitigando | Resolvido
        public int? EmpresasAfetadas { get; set; }
        public Guid? AtribuidoAId { get; set; }
        public string? AtribuidoA { get; set; }
        public DateTime CriadoEm { get; set; }
        public DateTime AtualizadoEm { get; set; }
        public DateTime? ResolvidoEm { get; set; }
    }

    public class EventoAlertaDto
    {
        public DateTime OcorridoEm { get; set; }
        public string Descricao { get; set; } = string.Empty;
        public string Autor { get; set; } = "Sistema";
    }

    public class AlertaDetalheDto : AlertaResumoDto
    {
        public string? Descricao { get; set; }
        public List<EventoAlertaDto> Eventos { get; set; } = new();
    }

    public class ListaAlertasDto
    {
        public ContagemAlertasDto Contagem { get; set; } = new();
        public List<AlertaResumoDto> Itens { get; set; } = new();
    }

    public class AtualizarStatusAlertaDto
    {
        public string Status { get; set; } = string.Empty;       // Investigando | Mitigando | Resolvido (ou Aberto para reabrir)
        public string? Comentario { get; set; }
    }

    public class AtribuirAlertaDto
    {
        public Guid? AdministradorId { get; set; }               // null = tira a atribuição
    }

    public class ComentarioAlertaDto
    {
        public string Texto { get; set; } = string.Empty;
    }
}

namespace Perg.Api.DTOs.BackofficeDto
{
    // GET /api/backoffice/empresas/atencao: lista + números do card "N empresas sem problemas"
    public class EmpresasAtencaoDto
    {
        public int TotalEmpresasAtivas { get; set; }
        public int SemProblemas { get; set; }
        public int ComAtencao { get; set; }
        public List<EmpresaAtencaoDto> Itens { get; set; } = new();
    }

    // ===== Busca do cabeçalho (GET /api/backoffice/busca?q=) =====
    public class PedidoBuscaDto
    {
        public Guid Id { get; set; }
        public int NumeroPedido { get; set; }
        public string? NumeroExterno { get; set; }
        public string? IdExterno { get; set; }
        public string ClienteNome { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public Guid EmpresaId { get; set; }
        public string EmpresaNome { get; set; } = string.Empty;
        public DateTime CriadoEm { get; set; }
    }

    public class EmpresaBuscaDto
    {
        public Guid Id { get; set; }
        public string NomeFantasia { get; set; } = string.Empty;
        public string RazaoSocial { get; set; } = string.Empty;
        public string Cnpj { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;   // Ativa | Suspensa | Cancelada
    }

    public class ResultadoBuscaDto
    {
        public string Termo { get; set; } = string.Empty;
        public List<PedidoBuscaDto> Pedidos { get; set; } = new();
        public List<EmpresaBuscaDto> Empresas { get; set; } = new();
    }
}
