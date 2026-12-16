using System.Net.Http.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador REAL (solo lectura): GET /api/v1/public/carta de la API de demostración.
/// Se activa con "Modo": "Api" en wwwroot/appsettings.json. Necesita CORS o mismo origen.
/// La API actual devuelve una sola carta y no recibe la sede: el filtro por sucursal depende del
/// contexto validado de la mesa (contrato pendiente). Por eso no se envía ningún parámetro inventado;
/// la caché sí se separa por sede para que el cambio de local no reutilice datos de otro.
/// </summary>
public sealed class CatalogoServiceApi(HttpClient http) : ICatalogoService
{
    public const string Ruta = "api/v1/public/carta";

    private static readonly TimeSpan Vigencia = TimeSpan.FromSeconds(30);

    private readonly Dictionary<Guid, (CartaDto Carta, DateTime CargadaUtc)> _cache = [];

    public bool EsSimulado => false;

    public async Task<CartaDto> ObtenerCartaAsync(Guid sucursalId, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(sucursalId, out var guardada) && DateTime.UtcNow - guardada.CargadaUtc < Vigencia)
        {
            return guardada.Carta;
        }

        return await ObtenerCartaSinCacheAsync(sucursalId, ct);
    }

    /// <summary>Siempre consulta la API (antes de enviar un pedido no se usa la caché de 30 s).</summary>
    public async Task<CartaDto> ObtenerCartaSinCacheAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var carta = await http.GetFromJsonAsync<CartaDto>(Ruta, ct)
                    ?? throw new InvalidOperationException("La API devolvió una carta vacía.");
        _cache[sucursalId] = (carta, DateTime.UtcNow);
        return carta;
    }
}
