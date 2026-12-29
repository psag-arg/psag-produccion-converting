using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PSAG.Mantenimiento.Domain.Entities;

namespace PSAG.Mantenimiento.Infrastructure.Data.Configurations;

public class LineaConfiguration : IEntityTypeConfiguration<Linea>
{
    public void Configure(EntityTypeBuilder<Linea> builder)
    {
        // T-1251 ajuste: el CHECK CK_ABM_Lineas_VelocidadMaxima (NULL o 100 a 2000) está sólo en el script 50 (SQL Server): en
        // SQLite el decimal se guarda como texto y el CHECK numérico no anda. La API valida lo mismo (VelocidadVisibleReglas).
        builder.ToTable("ABM_Lineas", "mnt");

        builder.HasKey(x => x.LineaId);

        // Como en la base (04_create_tables.sql: NVARCHAR(50)).
        builder.Property(x => x.Codigo)
            .IsRequired()
            .HasMaxLength(50);

        builder.Property(x => x.Nombre)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(x => x.Descripcion)
            .HasMaxLength(500);

        // T-1251 ajuste (script 50): decimal(6,1) NULL, null = 700 m/min.
        builder.Property(x => x.VelocidadMaximaMetrosMinuto).HasPrecision(6, 1);

        builder.Property(x => x.CreadoPorUsuarioId)
            .IsRequired()
            .HasMaxLength(450);

        builder.Property(x => x.ModificadoPorUsuarioId)
            .IsRequired()
            .HasMaxLength(450);

        builder.HasIndex(x => x.Nombre)
            .IsUnique();

        // Como UQ_Lineas_Codigo de producción (script 05): sin esto, en SQLite no se probaba el duplicado (T-1118).
        builder.HasIndex(x => x.Codigo)
            .IsUnique();

        builder.HasIndex(x => x.Activo);
    }
}
