using Microsoft.EntityFrameworkCore;

namespace SisRestaurant.Api.Datos;

// El esquema se instala mediante datos/mysql. La API no crea ni modifica tablas al arrancar.
public sealed class CentralDbContext(DbContextOptions<CentralDbContext> opciones) : DbContext(opciones)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var carta = modelBuilder.Entity<ArticuloCarta>();
        carta.HasNoKey().ToView("CartaPublicada");
        carta.Property(x => x.Precio).HasPrecision(18, 2);
        carta.Property(x => x.Disponible).HasColumnType("tinyint(1)");
        carta.Property(x => x.EmpresaId).HasColumnType("char(36)");
        carta.Property(x => x.SucursalId).HasColumnType("char(36)");
        carta.Property(x => x.ProductoId).HasColumnType("char(36)");
        carta.Property(x => x.CategoriaId).HasColumnType("char(36)");
    }

    // Resolver ambos identificadores desde el contexto autorizado, nunca desde la carta pública.
    public Task<List<ArticuloCarta>> LeerCartaAsync(Guid empresaId, Guid sucursalId,
        CancellationToken cancelacion = default) =>
        Set<ArticuloCarta>().AsNoTracking()
            .Where(x => x.EmpresaId == empresaId && x.SucursalId == sucursalId)
            .OrderBy(x => x.Orden).ThenBy(x => x.Categoria).ThenBy(x => x.Nombre)
            .ThenBy(x => x.ProductoId).ToListAsync(cancelacion);
}

public sealed class ArticuloCarta
{
    public Guid EmpresaId { get; init; }
    public Guid SucursalId { get; init; }
    public Guid CategoriaId { get; init; }
    public Guid ProductoId { get; init; }
    public long VersionCarta { get; init; }
    public required string Moneda { get; init; }
    public required string Categoria { get; init; }
    public int Orden { get; init; }
    public required string Nombre { get; init; }
    public string? Descripcion { get; init; }
    public string? ImagenUrl { get; init; }
    public decimal Precio { get; init; }
    public bool Disponible { get; init; }
}
