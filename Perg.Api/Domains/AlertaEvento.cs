namespace Perg.Api.Domains;

// Linha do tempo de um alerta (aberto, mudou de severidade, comentário, resolvido). Tabela alerta_eventos.
public partial class AlertaEvento
{
    public Guid Id { get; set; }

    public Guid AlertaId { get; set; }

    public string Descricao { get; set; } = null!;

    // Null = o próprio sistema
    public Guid? AdministradorId { get; set; }

    public DateTime OcorridoEm { get; set; }

    public virtual Alerta Alerta { get; set; } = null!;
}
