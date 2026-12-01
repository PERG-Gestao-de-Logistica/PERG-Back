using Perg.Api.Domains.Enums;

namespace Perg.Api.Domains;

// Alertas do backoffice, abertos e resolvidos pelo AvaliadorAlertas. Tabela alertas.
public partial class Alerta
{
    public Guid Id { get; set; }

    // Regra que abriu o alerta (ex.: "api_latencia"): só um alerta aberto por chave
    public string Chave { get; set; } = null!;

    public SeveridadeAlerta Severidade { get; set; }

    public string Titulo { get; set; } = null!;

    public string? Descricao { get; set; }

    public string Origem { get; set; } = null!;

    public StatusAlerta Status { get; set; }

    public int? EmpresasAfetadas { get; set; }

    public Guid? AtribuidoA { get; set; }

    public DateTime CriadoEm { get; set; }

    public DateTime AtualizadoEm { get; set; }

    public DateTime? ResolvidoEm { get; set; }

    public virtual ICollection<AlertaEvento> Eventos { get; set; } = new List<AlertaEvento>();
}
