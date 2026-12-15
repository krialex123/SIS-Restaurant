using System.Net.Http.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Lee wwwroot/demo/carta-demo.json (mismo formato que GET /api/v1/public/carta). No es una base de datos.
/// </summary>
public sealed class CatalogoServiceSimulado(HttpClient http, TimeSpan? latencia = null) : ICatalogoService
{
    public const string RutaDemo = "demo/carta-demo.json";

    private CartaDto? _cache;

    public bool EsSimulado => true;

    public async Task<CartaDto> ObtenerCartaAsync(CancellationToken ct = default)
    {
        if (_cache is not null)
        {
            return _cache;
        }

        if (latencia is { } espera && espera > TimeSpan.Zero)
        {
            await Task.Delay(espera, ct);
        }

        _cache = await http.GetFromJsonAsync<CartaDto>(RutaDemo, ct)
                 ?? throw new InvalidOperationException("No se pudo leer la carta demo.");
        return _cache;
    }
}
