using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador REAL de mesa y sesión contra la API:
/// <list type="bullet">
/// <item><c>POST /api/v1/public/mesa/validar</c>: valida el QR y devuelve sede, salón y número.</item>
/// <item><c>POST /api/v1/public/mesa/sesion</c>: abre o reutiliza la sesión del comensal y obtiene el Bearer (<see cref="ContextoMesa.TokenComensal"/>).</item>
/// </list>
/// El token del QR nunca se usa como credencial de pedidos. Si ya existe una sesión vigente en esta pestaña para el mismo QR,
/// se reutiliza para nuevas rondas sin crear otra sesión de comensal.
/// </summary>
public sealed class MesaServiceApi(
    HttpClient http,
    TimeProvider? reloj = null,
    Func<ContextoMesa?>? contextoActual = null) : IMesaService
{
    public const string RutaValidar = "api/v1/public/mesa/validar";
    public const string RutaSesion = "api/v1/public/mesa/sesion";

    private static readonly JsonSerializerOptions JsonOpciones = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private readonly Dictionary<string, ContextoMesa> _sesiones = new(StringComparer.Ordinal);

    public async Task<ResultadoValidacionMesa> ValidarAsync(
        string? token,
        IdentidadComensal? anterior = null,
        CancellationToken ct = default)
    {
        var limpio = token?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(limpio))
        {
            return ResultadoValidacionMesa.Error(EstadoQr.Invalido);
        }

        ValidacionMesaApi? mesa;
        try
        {
            using var respValidar = await http.PostAsJsonAsync(RutaValidar, new SolicitudQrApi(limpio), JsonOpciones, ct);
            if (respValidar.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
            {
                _sesiones.Remove(limpio);
                return ResultadoValidacionMesa.Error(EstadoQr.Invalido);
            }

            if (respValidar.StatusCode == HttpStatusCode.Gone)
            {
                _sesiones.Remove(limpio);
                return ResultadoValidacionMesa.Error(EstadoQr.Revocado);
            }

            if (!respValidar.IsSuccessStatusCode)
            {
                return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
            }

            mesa = await respValidar.Content.ReadFromJsonAsync<ValidacionMesaApi>(JsonOpciones, ct);
            if (mesa is null || mesa.SucursalId == Guid.Empty || mesa.MesaId == Guid.Empty || mesa.Numero <= 0)
            {
                return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
            }
        }
        catch (Exception ex) when (EsErrorDeRed(ex, ct))
        {
            return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
        }

        var ahora = _reloj.GetUtcNow();
        if (BuscarSesionReutilizable(limpio, mesa, anterior, ahora) is { } reutilizada)
        {
            _sesiones[limpio] = reutilizada;
            return ResultadoValidacionMesa.Valido(reutilizada);
        }

        try
        {
            using var respSesion = await http.PostAsJsonAsync(RutaSesion, new SolicitudQrApi(limpio), JsonOpciones, ct);
            if (respSesion.StatusCode == HttpStatusCode.Forbidden)
            {
                _sesiones.Remove(limpio);
                return ResultadoValidacionMesa.Error(EstadoQr.MesaNoHabilitada);
            }

            if (respSesion.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
            {
                _sesiones.Remove(limpio);
                return ResultadoValidacionMesa.Error(EstadoQr.Invalido);
            }

            if (respSesion.StatusCode == HttpStatusCode.Gone)
            {
                _sesiones.Remove(limpio);
                return ResultadoValidacionMesa.Error(EstadoQr.Revocado);
            }

            if (!respSesion.IsSuccessStatusCode)
            {
                return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
            }

            var sesion = await respSesion.Content.ReadFromJsonAsync<SesionComensalApi>(JsonOpciones, ct);
            if (sesion is null || sesion.SesionMesaId == Guid.Empty || sesion.SesionComensalId == Guid.Empty
                || string.IsNullOrWhiteSpace(sesion.Token))
            {
                return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
            }

            var vence = sesion.VenceUtc <= mesa.VenceUtc ? sesion.VenceUtc : mesa.VenceUtc;
            var contexto = new ContextoMesa(
                Token: limpio,
                SucursalId: mesa.SucursalId,
                Sede: mesa.Sede,
                MesaId: mesa.MesaId,
                Salon: mesa.Salon,
                Numero: mesa.Numero,
                VenceUtc: vence,
                SesionMesaId: sesion.SesionMesaId,
                SalonId: default,
                SesionComensalId: sesion.SesionComensalId,
                TokenComensal: sesion.Token);

            _sesiones[limpio] = contexto;
            return ResultadoValidacionMesa.Valido(contexto);
        }
        catch (Exception ex) when (EsErrorDeRed(ex, ct))
        {
            return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
        }
    }

    public Task<EstadoSesionMesa> VerificarSesionAsync(ContextoMesa contexto, Guid sesionComensalId, CancellationToken ct = default)
    {
        if (!contexto.TieneSesion || string.IsNullOrWhiteSpace(contexto.TokenComensal))
        {
            return Task.FromResult(EstadoSesionMesa.SinSesion);
        }

        if (contexto.SesionComensalId != sesionComensalId)
        {
            return Task.FromResult(EstadoSesionMesa.ComensalNoRegistrado);
        }

        return Task.FromResult(contexto.Vigente(_reloj.GetUtcNow()) ? EstadoSesionMesa.Vigente : EstadoSesionMesa.Vencida);
    }

    private ContextoMesa? BuscarSesionReutilizable(string qr, ValidacionMesaApi mesa, IdentidadComensal? anterior, DateTimeOffset ahora)
    {
        ContextoMesa? candidata = _sesiones.TryGetValue(qr, out var guardada) ? guardada : null;
        if (candidata is null && contextoActual?.Invoke() is { } actual && string.Equals(actual.Token, qr, StringComparison.Ordinal))
        {
            candidata = actual;
        }

        if (candidata is null || !candidata.TieneSesion || string.IsNullOrWhiteSpace(candidata.TokenComensal))
        {
            return null;
        }

        if (!candidata.Vigente(ahora) || candidata.SucursalId != mesa.SucursalId || candidata.MesaId != mesa.MesaId)
        {
            return null;
        }

        if (anterior is not null && (candidata.SesionMesaId != anterior.SesionMesaId || candidata.SesionComensalId != anterior.SesionComensalId))
        {
            return null;
        }

        // Actualiza metadatos visibles de la mesa por si cambió el nombre de sede/salón, conservando el Bearer y la sesión.
        return candidata with { Sede = mesa.Sede, Salon = mesa.Salon, Numero = mesa.Numero };
    }

    private static bool EsErrorDeRed(Exception ex, CancellationToken ct)
        => ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested);

    private sealed record SolicitudQrApi(string Token);

    private sealed record ValidacionMesaApi(
        string Token,
        Guid SucursalId,
        string Sede,
        Guid MesaId,
        string Salon,
        int Numero,
        DateTimeOffset VenceUtc);

    private sealed record SesionComensalApi(
        Guid SesionMesaId,
        Guid SesionComensalId,
        string Token,
        DateTimeOffset VenceUtc);
}
