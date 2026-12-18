using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Lee la carta de una sede. Adaptadores: <c>Api/CatalogoServiceApi</c> y <c>Simulado/CatalogoServiceSimulado</c>.</summary>
public interface ICatalogoService
{
    /// <summary>True cuando los datos vienen de wwwroot/demo (no de la API).</summary>
    bool EsSimulado { get; }

    Task<CartaDto> ObtenerCartaAsync(Guid sucursalId, CancellationToken ct = default);

    /// <summary>
    /// Lee la carta sin usar caché. Se usa justo antes de enviar un pedido para revalidar precios y disponibilidad.
    /// Por defecto equivale a <see cref="ObtenerCartaAsync"/> (el simulado no caduca).
    /// </summary>
    Task<CartaDto> ObtenerCartaSinCacheAsync(Guid sucursalId, CancellationToken ct = default)
        => ObtenerCartaAsync(sucursalId, ct);

    /// <summary>Devuelve el producto solo si está publicado en la sede; si no, null.</summary>
    async Task<ProductoDto?> ObtenerProductoAsync(Guid sucursalId, Guid id, CancellationToken ct = default)
        => (await ObtenerCartaAsync(sucursalId, ct)).Productos.FirstOrDefault(p => p.Id == id && p.Publicado);
}
