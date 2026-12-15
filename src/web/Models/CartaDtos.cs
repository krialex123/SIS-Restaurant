namespace SisRestaurant.Web.Models;

// REAL: mismo formato que GET /api/v1/public/carta (src/api/Endpoints/DemoEndpoints.cs
// y docs/arquitectura/diseno-tecnico-v0.2.md §4). Ids Guid, importes en PEN con 2 decimales.
public sealed record CartaDto(
    int Version,
    string Moneda,
    bool RestauranteDisponible,
    IReadOnlyList<CategoriaDto> Categorias,
    IReadOnlyList<ProductoDto> Productos);

public sealed record CategoriaDto(Guid Id, string Nombre);

public sealed record ProductoDto(
    Guid Id,
    Guid CategoriaId,
    string Nombre,
    string? Descripcion,
    string? ImagenUrl,
    decimal Precio,
    bool Disponible);
