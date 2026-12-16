using System.Net.Http.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador SIMULADO: lee la carta de cada sede desde wwwroot/demo (mismo formato que GET /api/v1/public/carta).
/// No es una base de datos.
/// </summary>
public sealed class CatalogoServiceSimulado(HttpClient http, TimeSpan? latencia = null) : ICatalogoService
{
    /// <summary>Carta de la sede Centro (se conserva la ruta de la Fase 1).</summary>
    public const string RutaDemo = "demo/carta-demo.json";

    private readonly Dictionary<Guid, CartaDto> _cache = [];

    public bool EsSimulado => true;

    public async Task<CartaDto> ObtenerCartaAsync(Guid sucursalId, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(sucursalId, out var guardada))
        {
            return guardada;
        }

        var sede = SedesDemo.Buscar(sucursalId)
                   ?? throw new InvalidOperationException("La sede no tiene carta de demostración.");

        if (latencia is { } espera && espera > TimeSpan.Zero)
        {
            await Task.Delay(espera, ct);
        }

        var carta = await http.GetFromJsonAsync<CartaDto>(sede.ArchivoCarta, ct)
                    ?? throw new InvalidOperationException("No se pudo leer la carta demo.");
        _cache[sucursalId] = carta;
        return carta;
    }
}
