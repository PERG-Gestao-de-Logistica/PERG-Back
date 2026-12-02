using System;
using System.Collections.Generic;

namespace Perg.Api.Domains;

public partial class Plano
{
    public Guid Id { get; set; }

    public string Nome { get; set; } = null!;

    public decimal PrecoMensal { get; set; }

    public int? LimitePedidosMes { get; set; }

    // Identificador fixo usado pelo front (standard, professional, enterprise, demo); null = plano antigo
    public string? Codigo { get; set; }

    // Enterprise: preço negociado com o comercial, não dá para assinar sozinho
    public bool SobConsulta { get; set; }

    // Ordem dos cards na tela
    public short Ordem { get; set; }

    public bool Ativo { get; set; }

    public DateTime CriadoEm { get; set; }

    public virtual ICollection<Assinatura> Assinaturas { get; set; } = new List<Assinatura>();
}
