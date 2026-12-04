using Microsoft.EntityFrameworkCore;
using Perg.Api.Applications.Importacoes;
using Perg.Api.Applications.Integracoes;
using Perg.Api.Contexts;
using Perg.Api.Domains.Enums;
using Perg.Api.Interfaces;

namespace Perg.Api.Repositories
{
    // Leitura só: o backoffice olha todas as lojas, então ignora o filtro por empresa
    public class MonitoramentoRepository : IMonitoramentoRepository
    {
        private readonly PergDbContext _context;

        public MonitoramentoRepository(PergDbContext context)
        {
            _context = context;
        }

        public bool BancoResponde() => _context.Database.CanConnect();

        public List<(string Topico, DateTime CriadoEm)> OutboxPendentes() =>
            _context.Outbox.AsNoTracking()
                .Where(o => o.PublicadoEm == null)
                .Select(o => new { o.Topico, o.CriadoEm })
                .AsEnumerable()
                .Select(o => (o.Topico, o.CriadoEm))
                .ToList();

        public List<(string Topico, DateTime CriadoEm, DateTime PublicadoEm)> OutboxPublicadosDesde(DateTime desde) =>
            _context.Outbox.AsNoTracking()
                .Where(o => o.PublicadoEm != null && o.PublicadoEm >= desde)
                .Select(o => new { o.Topico, o.CriadoEm, PublicadoEm = o.PublicadoEm!.Value })
                .AsEnumerable()
                .Select(o => (o.Topico, o.CriadoEm, o.PublicadoEm))
                .ToList();

        public List<DateTime> OutboxCriadosDesde(DateTime desde) =>
            _context.Outbox.AsNoTracking().Where(o => o.CriadoEm >= desde).Select(o => o.CriadoEm).ToList();

        public List<(DateTime CriadoEm, DateTime? IniciadaEm, DateTime? ConcluidaEm, bool Falhou, bool EmAberto)> RoteirizacoesDesde(DateTime desde) =>
            _context.Roteirizacoes.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.CriadoEm >= desde || r.ConcluidaEm >= desde)
                .Select(r => new
                {
                    r.CriadoEm,
                    r.IniciadaEm,
                    r.ConcluidaEm,
                    Falhou = r.Status == StatusRoteirizacao.Falhou,
                    EmAberto = r.Status == StatusRoteirizacao.Pendente || r.Status == StatusRoteirizacao.Processando
                })
                .AsEnumerable()
                .Select(r => (r.CriadoEm, r.IniciadaEm, r.ConcluidaEm, r.Falhou, r.EmAberto))
                .ToList();

        public List<DateTime> RoteirizacoesEmAberto() =>
            _context.Roteirizacoes.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.Status == StatusRoteirizacao.Pendente || r.Status == StatusRoteirizacao.Processando)
                .Select(r => r.CriadoEm)
                .ToList();

        public List<(DateTime CriadoEm, DateTime ProximaTentativaEm, int Tentativas)> WebhooksPendentes() =>
            _context.WebhookEntregas.IgnoreQueryFilters().AsNoTracking()
                .Where(w => w.Status == StatusWebhookEntrega.Pendente)
                .Select(w => new { w.CriadoEm, w.ProximaTentativaEm, w.Tentativas })
                .AsEnumerable()
                .Select(w => (w.CriadoEm, w.ProximaTentativaEm, w.Tentativas))
                .ToList();

        public List<(DateTime CriadoEm, DateTime? EntregueEm, bool Falhou)> WebhooksDesde(DateTime desde) =>
            _context.WebhookEntregas.IgnoreQueryFilters().AsNoTracking()
                .Where(w => w.CriadoEm >= desde || w.EntregueEm >= desde)
                .Select(w => new { w.CriadoEm, w.EntregueEm, Falhou = w.Status == StatusWebhookEntrega.Falhou })
                .AsEnumerable()
                .Select(w => (w.CriadoEm, w.EntregueEm, w.Falhou))
                .ToList();

        public List<DateTime> ImportacoesEmAndamento() =>
            _context.Importacoes.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.Status == StatusImportacao.Processando)
                .Select(i => i.CriadoEm)
                .ToList();

        public List<(DateTime CriadoEm, DateTime? ConcluidaEm, bool Falhou)> ImportacoesDesde(DateTime desde) =>
            _context.Importacoes.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.CriadoEm >= desde || i.ConcluidaEm >= desde)
                .Select(i => new { i.CriadoEm, i.ConcluidaEm, Falhou = i.Status == StatusImportacao.Falhou })
                .AsEnumerable()
                .Select(i => (i.CriadoEm, i.ConcluidaEm, i.Falhou))
                .ToList();

        public List<(Guid Id, string Nome)> EmpresasAtivas() =>
            _context.Empresas.IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.Status == StatusEmpresa.Ativa)
                .Select(e => new { e.Id, e.NomeFantasia })
                .AsEnumerable()
                .Select(e => (e.Id, e.NomeFantasia))
                .ToList();

        // Assinatura vigente = qualquer uma que não foi cancelada (status 3)
        public List<(Guid EmpresaId, short Status, DateOnly? Vencimento, string Plano, decimal Preco, int? Limite)> AssinaturasVigentes() =>
            _context.Assinaturas.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.Status != 3)
                .Select(a => new { a.EmpresaId, a.Status, a.ProximoVencimento, a.Plano.Nome, a.Plano.PrecoMensal, a.Plano.LimitePedidosMes })
                .AsEnumerable()
                .Select(a => (a.EmpresaId, a.Status, a.ProximoVencimento, a.Nome, a.PrecoMensal, a.LimitePedidosMes))
                .ToList();

        public (string Nome, decimal Preco, int? Limite)? PlanoGratis() =>
            _context.Planos.AsNoTracking()
                .Where(p => p.Ativo && p.PrecoMensal == 0 && !p.SobConsulta)
                .OrderBy(p => p.CriadoEm)
                .Select(p => new { p.Nome, p.PrecoMensal, p.LimitePedidosMes })
                .AsEnumerable()
                .Select(p => ((string Nome, decimal Preco, int? Limite)?)(p.Nome, p.PrecoMensal, p.LimitePedidosMes))
                .FirstOrDefault();

        public Dictionary<Guid, int> PedidosPorEmpresa(DateTime de, DateTime ate) =>
            _context.Pedidos.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.CriadoEm >= de && p.CriadoEm < ate)
                .GroupBy(p => p.EmpresaId)
                .Select(g => new { g.Key, Total = g.Count() })
                .ToDictionary(x => x.Key, x => x.Total);

        public List<EmpresaListagem> TodasEmpresas() =>
            _context.Empresas.IgnoreQueryFilters().AsNoTracking()
                .Select(e => new
                {
                    e.Id, e.NomeFantasia, e.RazaoSocial, e.Cnpj, e.Email, e.Status, e.CriadoEm,
                    Origem = _context.Origens.IgnoreQueryFilters()
                        .Where(o => o.EmpresaId == e.Id)
                        .OrderByDescending(o => o.Padrao)
                        .Select(o => new { o.Cidade, o.Uf })
                        .FirstOrDefault()
                })
                .AsEnumerable()
                .Select(e => new EmpresaListagem(e.Id, e.NomeFantasia, e.RazaoSocial, e.Cnpj, e.Email,
                    (short)e.Status, e.CriadoEm, e.Origem?.Cidade, e.Origem?.Uf))
                .ToList();

        public List<AssinaturaListagem> AssinaturasVigentesComPlano() =>
            _context.Assinaturas.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.Status != 3)
                .Select(a => new
                {
                    a.EmpresaId, a.Status, a.ProximoVencimento, a.Plano.Nome, a.Plano.Codigo,
                    a.Plano.PrecoMensal, a.Plano.LimitePedidosMes, a.Plano.SobConsulta
                })
                .AsEnumerable()
                .Select(a => new AssinaturaListagem(a.EmpresaId, a.Status, a.ProximoVencimento, a.Nome, a.Codigo,
                    a.PrecoMensal, a.LimitePedidosMes, a.SobConsulta))
                .ToList();

        public Dictionary<Guid, (int Total, DateTime Ultimo)> PedidosTotaisPorEmpresa() =>
            _context.Pedidos.IgnoreQueryFilters().AsNoTracking()
                .GroupBy(p => p.EmpresaId)
                .Select(g => new { g.Key, Total = g.Count(), Ultimo = g.Max(p => p.CriadoEm) })
                .ToDictionary(x => x.Key, x => (x.Total, x.Ultimo));

        public List<Guid> EmpresasComWebhookFalhando(DateTime desde) =>
            _context.WebhookEntregas.IgnoreQueryFilters().AsNoTracking()
                .Where(w => w.Status == StatusWebhookEntrega.Falhou && w.CriadoEm >= desde)
                .Select(w => w.EmpresaId)
                .Distinct()
                .ToList();
    }
}
