namespace SisRestaurant.Web.Models;

// REAL: mismo formato que GET /api/v1/public/carta (src/api/Endpoints/DemoEndpoints.cs
// y docs/arquitectura/diseno-tecnico-v0.2.md §4). Ids Guid, importes en PEN con 2 decimales.
// Version es long: corresponde a VersionCarta BIGINT de MySQL (long VersionCarta en el modelo del backend).
public sealed record CartaDto(
    long Version,
    string Moneda,
    bool RestauranteDisponible,
    IReadOnlyList<CategoriaDto> Categorias,
    IReadOnlyList<ProductoDto> Productos);

public sealed record CategoriaDto(Guid Id, string Nombre);

/// <param name="Publicado">
/// Opcional. La API de demostración no lo envía (se asume <c>true</c>). Refleja ProductoSucursal.Publicado:
/// un plato no publicado no se muestra; uno publicado pero no disponible se muestra como agotado.
/// </param>
public sealed record ProductoDto(
    Guid Id,
    Guid CategoriaId,
    string Nombre,
    string? Descripcion,
    string? ImagenUrl,
    decimal Precio,
    bool Disponible,
    bool Publicado = true);
