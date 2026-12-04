namespace Perg.Api.Interfaces
{
    // Números das filas internas para o painel do backoffice (todas as lojas)
    public interface IMonitoramentoRepository
    {
        bool BancoResponde();

        // Outbox (eventos de pedido e rota): pendentes e publicados
        List<(string Topico, DateTime CriadoEm)> OutboxPendentes();
        List<(string Topico, DateTime CriadoEm, DateTime PublicadoEm)> OutboxPublicadosDesde(DateTime desde);
        List<DateTime> OutboxCriadosDesde(DateTime desde);

        // Roteirizações (OR-Tools)
        List<(DateTime CriadoEm, DateTime? IniciadaEm, DateTime? ConcluidaEm, bool Falhou, bool EmAberto)> RoteirizacoesDesde(DateTime desde);
        List<DateTime> RoteirizacoesEmAberto();

        // Entregas de webhook
        List<(DateTime CriadoEm, DateTime ProximaTentativaEm, int Tentativas)> WebhooksPendentes();
        List<(DateTime CriadoEm, DateTime? EntregueEm, bool Falhou)> WebhooksDesde(DateTime desde);

        // Importações de planilha
        List<DateTime> ImportacoesEmAndamento();
        List<(DateTime CriadoEm, DateTime? ConcluidaEm, bool Falhou)> ImportacoesDesde(DateTime desde);

        // Empresas que pedem atenção / alertas
        List<(Guid Id, string Nome)> EmpresasAtivas();
        List<(Guid EmpresaId, short Status, DateOnly? Vencimento, string Plano, decimal Preco, int? Limite)> AssinaturasVigentes();
        (string Nome, decimal Preco, int? Limite)? PlanoGratis();
        Dictionary<Guid, int> PedidosPorEmpresa(DateTime de, DateTime ate);
        List<Guid> EmpresasComWebhookFalhando(DateTime desde);

        // Tela de empresas do backoffice (todas, de qualquer status)
        List<EmpresaListagem> TodasEmpresas();
        List<AssinaturaListagem> AssinaturasVigentesComPlano();
        Dictionary<Guid, (int Total, DateTime Ultimo)> PedidosTotaisPorEmpresa();
    }

    public record EmpresaListagem(Guid Id, string NomeFantasia, string RazaoSocial, string Cnpj, string Email,
        short Status, DateTime CriadoEm, string? Cidade, string? Uf);

    public record AssinaturaListagem(Guid EmpresaId, short Status, DateOnly? Vencimento, string Plano, string? Codigo,
        decimal Preco, int? Limite, bool SobConsulta);
}
