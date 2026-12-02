using Perg.Api.Domains;

namespace Perg.Api.Applications.Assinaturas
{
    // Mesmos planos da landing page + Demo (grátis e sem limite, usado nas demonstrações).
    // Só entra num banco vazio; num banco existente, a migração 2026-12-02_planos.sql faz a troca.
    public static class PlanosPadrao
    {
        public const string CodigoDemo = "demo";

        public static List<Plano> Criar()
        {
            return
            [
                Novo("Standard", "standard", 299m, 500, false, 1),
                Novo("Professional", "professional", 699m, 5000, false, 2),
                Novo("Enterprise", "enterprise", 0m, null, true, 3),
                Novo("Demo", CodigoDemo, 0m, null, false, 4)
            ];
        }

        private static Plano Novo(string nome, string codigo, decimal preco, int? limite, bool sobConsulta, short ordem) => new()
        {
            Id = Guid.CreateVersion7(),
            Nome = nome,
            Codigo = codigo,
            PrecoMensal = preco,
            LimitePedidosMes = limite,
            SobConsulta = sobConsulta,
            Ordem = ordem,
            Ativo = true
        };
    }
}
