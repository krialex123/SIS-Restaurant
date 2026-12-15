using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

public interface ICatalogoService
{
    /// <summary>True cuando los datos vienen de wwwroot/demo (no de la API).</summary>
    bool EsSimulado { get; }

    Task<CartaDto> ObtenerCartaAsync(CancellationToken ct = default);

    async Task<ProductoDto?> ObtenerProductoAsync(Guid id, CancellationToken ct = default)
        => (await ObtenerCartaAsync(ct)).Productos.FirstOrDefault(p => p.Id == id);
}
