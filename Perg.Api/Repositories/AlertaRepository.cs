using Microsoft.EntityFrameworkCore;
using Perg.Api.Contexts;
using Perg.Api.Domains;
using Perg.Api.Domains.Enums;
using Perg.Api.Interfaces;

namespace Perg.Api.Repositories
{
    public class AlertaRepository : IAlertaRepository
    {
        private readonly PergDbContext _context;

        public AlertaRepository(PergDbContext context)
        {
            _context = context;
        }

        public List<Alerta> ListarAbertos() => _context.Alertas.Where(a => a.Status != StatusAlerta.Resolvido).ToList();

        // Mais graves primeiro; dentro da mesma severidade, os mais novos
        public List<Alerta> Listar(bool? resolvidos, int quantidade)
        {
            IQueryable<Alerta> consulta = _context.Alertas.AsNoTracking();
            if (resolvidos == true) consulta = consulta.Where(a => a.Status == StatusAlerta.Resolvido);
            if (resolvidos == false) consulta = consulta.Where(a => a.Status != StatusAlerta.Resolvido);
            // A severidade é gravada como texto: a ordem por gravidade é feita aqui, sobre os 500 mais recentes
            return consulta
                .OrderByDescending(a => a.CriadoEm)
                .Take(500)
                .AsEnumerable()
                .OrderBy(a => a.Status == StatusAlerta.Resolvido)
                .ThenBy(a => a.Severidade)
                .ThenByDescending(a => a.CriadoEm)
                .Take(quantidade)
                .ToList();
        }

        public Alerta? Obter(Guid id) => _context.Alertas.Include(a => a.Eventos).FirstOrDefault(a => a.Id == id);

        public void Adicionar(Alerta alerta) => _context.Alertas.Add(alerta);

        public void AdicionarEvento(AlertaEvento evento) => _context.AlertaEventos.Add(evento);

        public void Salvar() => _context.SaveChanges();
    }
}
