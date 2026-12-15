using System.Net.Http.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Listo pero NO requerido en la Fase 1: lee GET /api/v1/public/carta de la API (solo lectura).
/// Se activa con "Modo": "Api" en wwwroot/appsettings.json. Necesita CORS o mismo origen.
/// </summary>
public sealed class CatalogoServiceApi(HttpClient http) : ICatalogoService
{
    public const string Ruta = "api/v1/public/carta";

    private static readonly TimeSpan Vigencia = TimeSpan.FromSeconds(30);

    private CartaDto? _cache;
    private DateTime _cargadaUtc;

    public bool EsSimulado => false;

    public async Task<CartaDto> ObtenerCartaAsync(CancellationToken ct = default)
    {
        if (_cache is not null && DateTime.UtcNow - _cargadaUtc < Vigencia)
        {
            return _cache;
        }

        _cache = await http.GetFromJsonAsync<CartaDto>(Ruta, ct)
                 ?? throw new InvalidOperationException("La API devolvió una carta vacía.");
        _cargadaUtc = DateTime.UtcNow;
        return _cache;
    }
}
