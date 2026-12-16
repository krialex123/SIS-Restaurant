using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Lee la carta de una sede. Adaptadores: <c>Api/CatalogoServiceApi</c> y <c>Simulado/CatalogoServiceSimulado</c>.</summary>
public interface ICatalogoService
{
    /// <summary>True cuando los datos vienen de wwwroot/demo (no de la API).</summary>
    bool EsSimulado { get; }

    Task<CartaDto> ObtenerCartaAsync(Guid sucursalId, CancellationToken ct = default);

    /// <summary>Devuelve el producto solo si está publicado en la sede; si no, null.</summary>
    async Task<ProductoDto?> ObtenerProductoAsync(Guid sucursalId, Guid id, CancellationToken ct = default)
        => (await ObtenerCartaAsync(sucursalId, ct)).Productos.FirstOrDefault(p => p.Id == id && p.Publicado);
}
