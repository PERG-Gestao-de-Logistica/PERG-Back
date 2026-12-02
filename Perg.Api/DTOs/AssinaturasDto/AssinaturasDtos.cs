namespace Perg.Api.DTOs.AssinaturasDto
{
    public class LerPlanoDto
    {
        public Guid Id { get; set; }
        public string Nome { get; set; } = string.Empty;
        public decimal PrecoMensal { get; set; }
        public int? LimitePedidosMes { get; set; }   // null = ilimitado
        public string? Codigo { get; set; }          // standard, professional, enterprise, demo
        public bool SobConsulta { get; set; }        // Enterprise: falar com o comercial
    }

    public class LerAssinaturaDto
    {
        public LerPlanoDto Plano { get; set; } = new();
        public string Status { get; set; } = string.Empty;          // Ativa, Inadimplente
        public DateOnly? ProximoVencimento { get; set; }
        public int PedidosNoMes { get; set; }
        public string? LinkPagamento { get; set; }                  // fatura em aberto (boleto/Pix/cartão)
        // Plano pago sem fatura no Asaas (o Asaas falhou no cadastro): o painel oferece "Gerar fatura"
        public bool CobrancaPendente { get; set; }
    }

    public class TrocarPlanoDto
    {
        public Guid PlanoId { get; set; }
    }
}
