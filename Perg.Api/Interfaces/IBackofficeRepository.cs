using Perg.Api.Domains;
using Perg.Api.Domains.Enums;

namespace Perg.Api.Interfaces
{
    public interface IBackofficeRepository
    {
        Administrador? ObterAdministrador(Guid id);
        Administrador? ObterAdministradorPorEmail(string email);
        List<Administrador> ListarAdministradores();
        bool ExisteAdministrador();
        bool EmailAdministradorExiste(string email);
        void AdicionarAdministrador(Administrador administrador);

        List<Entregador> ListarEntregadores(StatusEntregador? status, string? busca, int quantidade);
        Dictionary<StatusEntregador, int> ContarEntregadoresPorStatus();
        Dictionary<Guid, string> NomesAdministradores();
        List<Pedido> BuscarPedidos(string termo, int quantidade);
        List<Empresa> BuscarEmpresas(string termo, int quantidade);
        Entregador? ObterEntregador(Guid id);
        DocumentoEntregador? ObterDocumento(Guid id);
        bool TemRotaEmAndamento(Guid entregadorId);

        void Salvar();
    }
}
