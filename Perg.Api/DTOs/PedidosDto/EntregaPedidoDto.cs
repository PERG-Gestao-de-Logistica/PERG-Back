using Perg.Api.Domains.Enums;

namespace Perg.Api.DTOs.PedidosDto
{
    // Quem levou o pedido e a avaliação da rota (a loja avalia a rota inteira, não cada pedido)
    public class EntregaPedidoDto
    {
        public Guid RotaId { get; set; }
        public StatusRota RotaStatus { get; set; }
        public Guid EntregadorId { get; set; }
        public string EntregadorNome { get; set; } = string.Empty;

        // Nota geral do entregador (média das avaliações de todas as lojas)
        public decimal? EntregadorNotaMedia { get; set; }
        public long EntregadorTotalAvaliacoes { get; set; }

        // Nota que esta loja deu para a rota; null se ainda não avaliou
        public short? AvaliacaoNota { get; set; }
        public string? AvaliacaoComentario { get; set; }

        // Rota concluída, sem avaliação e dentro do prazo (30 dias)
        public bool PodeAvaliar { get; set; }
    }
}
