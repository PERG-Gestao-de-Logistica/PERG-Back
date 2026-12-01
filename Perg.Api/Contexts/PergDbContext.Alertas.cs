using Microsoft.EntityFrameworkCore;
using Perg.Api.Domains;

namespace Perg.Api.Contexts;

// Alertas do backoffice (escritos à mão, depois do scaffold)
public partial class PergDbContext
{
    public virtual DbSet<Alerta> Alertas { get; set; }
    public virtual DbSet<AlertaEvento> AlertaEventos { get; set; }

    private static void ConfigurarAlertas(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Alerta>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("alertas_pkey");
            entity.ToTable("alertas");
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.Chave).HasMaxLength(60).HasColumnName("chave");
            entity.Property(e => e.Severidade).HasColumnName("severidade");
            entity.Property(e => e.Titulo).HasMaxLength(150).HasColumnName("titulo");
            entity.Property(e => e.Descricao).HasColumnName("descricao");
            entity.Property(e => e.Origem).HasMaxLength(60).HasColumnName("origem");
            entity.Property(e => e.Status).HasColumnName("status");
            entity.Property(e => e.EmpresasAfetadas).HasColumnName("empresas_afetadas");
            entity.Property(e => e.AtribuidoA).HasColumnName("atribuido_a");
            entity.Property(e => e.CriadoEm).HasDefaultValueSql("now()").HasColumnName("criado_em");
            entity.Property(e => e.AtualizadoEm).HasDefaultValueSql("now()").HasColumnName("atualizado_em");
            entity.Property(e => e.ResolvidoEm).HasColumnName("resolvido_em");
        });

        modelBuilder.Entity<AlertaEvento>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("alerta_eventos_pkey");
            entity.ToTable("alerta_eventos");
            entity.Property(e => e.Id).HasDefaultValueSql("gen_random_uuid()").HasColumnName("id");
            entity.Property(e => e.AlertaId).HasColumnName("alerta_id");
            entity.Property(e => e.Descricao).HasColumnName("descricao");
            entity.Property(e => e.AdministradorId).HasColumnName("administrador_id");
            entity.Property(e => e.OcorridoEm).HasDefaultValueSql("now()").HasColumnName("ocorrido_em");
            entity.HasOne(d => d.Alerta).WithMany(p => p.Eventos).HasForeignKey(d => d.AlertaId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
