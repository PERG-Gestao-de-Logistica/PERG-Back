using Perg.Api.Domains;

namespace Perg.Api.Interfaces
{
    public interface IAlertaRepository
    {
        List<Alerta> ListarAbertos();
        List<Alerta> Listar(bool? resolvidos, int quantidade);
        Alerta? Obter(Guid id);
        void Adicionar(Alerta alerta);
        void AdicionarEvento(AlertaEvento evento);
        void Salvar();
    }
}
