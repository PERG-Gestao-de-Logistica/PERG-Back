using Perg.Api.Domains;

namespace Perg.Api.Interfaces
{
    public interface IRoteirizacaoRepository
    {
        List<Pedido> ListarPedidosProntos(Guid origemId);
        // Todos os pedidos com status novo da loja (para explicar os que não entram na rota)
        List<Pedido> ListarNovos();
        List<Pedido> ObterPedidos(List<Guid> ids);

        short ProximoNumeroRota(DateOnly dataOperacao);

        Roteirizacao? ObterPorId(Guid id);

        // Roteirização + rotas + paradas + pedidos alterados + eventos num único SaveChanges
        void Adicionar(Roteirizacao roteirizacao, List<Rota> rotas, List<PedidoEvento> eventos, List<Outbox> mensagens);
    }
}
