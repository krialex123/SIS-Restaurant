using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador REAL de carta por mesa: <c>POST /api/v1/public/carta/mesa</c> con <c>{"token":"&lt;QR&gt;"}</c>.
/// Sustituye el <c>GET /api/v1/public/carta</c> de demostración. Lee <c>version</c> como <see cref="long"/>, moneda,
/// categorías, productos y disponibilidad propios de la sucursal de la mesa. Nunca crea sesiones de comensal.
/// </summary>
public sealed class CatalogoServiceApi(
    HttpClient http,
    Func<Guid, string?> obtenerTokenQr,
    TimeProvider? reloj = null) : ICatalogoService
{
    public const string Ruta = "api/v1/public/carta/mesa";

    private static readonly TimeSpan Vigencia = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions JsonOpciones = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private readonly Dictionary<(Guid SucursalId, string Token), (CartaDto Carta, DateTimeOffset CargadaUtc)> _cache = [];

    public bool EsSimulado => false;

    public async Task<CartaDto> ObtenerCartaAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var token = ObtenerTokenValido(sucursalId);
        var clave = (sucursalId, token);
        if (_cache.TryGetValue(clave, out var guardada) && _reloj.GetUtcNow() - guardada.CargadaUtc < Vigencia)
        {
            return guardada.Carta;
        }

        return await ConsultarAsync(sucursalId, token, ct);
    }

    /// <summary>Siempre consulta la API sin caché (antes de enviar un pedido o ante 409 carta_cambiada).</summary>
    public Task<CartaDto> ObtenerCartaSinCacheAsync(Guid sucursalId, CancellationToken ct = default)
        => ConsultarAsync(sucursalId, ObtenerTokenValido(sucursalId), ct);

    private async Task<CartaDto> ConsultarAsync(Guid sucursalId, string token, CancellationToken ct)
    {
        using var respuesta = await http.PostAsJsonAsync(Ruta, new SolicitudQrApi(token), JsonOpciones, ct);
        if (respuesta.StatusCode == HttpStatusCode.Gone)
        {
            _cache.Remove((sucursalId, token));
            throw new SesionPedidoInvalidaException(EstadoSesionMesa.QrRevocado, MensajesQr.Sesion(EstadoSesionMesa.QrRevocado));
        }

        if (respuesta.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            _cache.Remove((sucursalId, token));
            throw new SesionPedidoInvalidaException(EstadoSesionMesa.OtraMesa, MensajesQr.Sesion(EstadoSesionMesa.OtraMesa));
        }

        respuesta.EnsureSuccessStatusCode();
        var carta = await respuesta.Content.ReadFromJsonAsync<CartaDto>(JsonOpciones, ct)
                    ?? throw new InvalidOperationException("La API devolvió una carta vacía.");
        _cache[(sucursalId, token)] = (carta, _reloj.GetUtcNow());
        return carta;
    }

    private string ObtenerTokenValido(Guid sucursalId)
    {
        var token = obtenerTokenQr(sucursalId)?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new SesionPedidoInvalidaException(EstadoSesionMesa.SinSesion, MensajesQr.EnvioBloqueado);
        }

        return token;
    }

    private sealed record SolicitudQrApi(string Token);
}
