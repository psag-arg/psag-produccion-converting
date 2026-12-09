using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PSAG.Mantenimiento.Domain.Entities;

namespace PSAG.Mantenimiento.Infrastructure.Data.Configurations;

public class EquipoConfiguration : IEntityTypeConfiguration<Equipo>
{
    public void Configure(EntityTypeBuilder<Equipo> builder)
    {
        builder.ToTable("ABM_Equipos", "mnt");

        builder.HasKey(x => x.EquipoId);

        builder.Property(x => x.Codigo)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(x => x.Nombre)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(x => x.Descripcion)
            .HasMaxLength(500);

        builder.Property(x => x.Critico)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(x => x.CreadoPorUsuarioId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(x => x.ModificadoPorUsuarioId)
            .IsRequired()
            .HasMaxLength(450);

        builder.HasOne(x => x.Linea)
            .WithMany(x => x.Equipos)
            .HasForeignKey(x => x.LineaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => x.LineaId);
        builder.HasIndex(x => x.Activo);
        // Como en producción (script 05, UQ_Equipos_Linea_Codigo): el código es único dentro de la línea, no global.
        builder.HasIndex(x => new { x.LineaId, x.Codigo }).IsUnique().HasDatabaseName("UQ_Equipos_Linea_Codigo");
        builder.HasIndex(x => new { x.LineaId, x.Nombre }).IsUnique();
    }
}
