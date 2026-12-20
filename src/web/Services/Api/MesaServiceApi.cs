using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador REAL de mesa y sesión contra la API:
/// <list type="bullet">
/// <item><c>POST /api/v1/public/mesa/validar</c>: valida el QR y devuelve sede, salón y número.</item>
/// <item><c>POST /api/v1/public/mesa/sesion</c>: abre o reutiliza la sesión del comensal y obtiene el Bearer (<see cref="ContextoMesa.TokenComensal"/>).</item>
/// </list>
/// El token del QR nunca se usa como credencial de pedidos. Si el servidor invalida una sesión antes de su vencimiento local
/// (401/403/410), <see cref="InvalidarSesion"/> la elimina de caché y registra su huella para no reutilizar jamás un token
/// rechazado; al volver a escanear un QR válido se solicita una sesión nueva al servidor.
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
    private readonly HashSet<string> _tokensRechazadosHash = new(StringComparer.Ordinal);
    private readonly HashSet<IdentidadComensal> _identidadesRechazadas = [];

    public void InvalidarSesion(ContextoMesa contexto)
    {
        if (!string.IsNullOrWhiteSpace(contexto.Token))
        {
            _sesiones.Remove(contexto.Token.Trim().ToLowerInvariant());
        }

        if (!string.IsNullOrWhiteSpace(contexto.TokenComensal))
        {
            _tokensRechazadosHash.Add(Huella(contexto.TokenComensal));
        }

        if (contexto.Identidad is { } identidad)
        {
            _identidadesRechazadas.Add(identidad);
        }
    }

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
            if (!respValidar.IsSuccessStatusCode)
            {
                var estado = await ClasificarErrorQrAsync(respValidar, ct);
                if (estado != EstadoQr.SinConexion)
                {
                    _sesiones.Remove(limpio);
                }

                return ResultadoValidacionMesa.Error(estado);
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
            // El identificador selecciona la cookie HttpOnly. La API verifica su contenido y vigencia.
            var recuperar = anterior is not null && !_identidadesRechazadas.Contains(anterior)
                ? anterior.SesionComensalId : (Guid?)null;
            using var respSesion = await http.PostAsJsonAsync(RutaSesion,
                new AperturaApi(limpio, recuperar), JsonOpciones, ct);
            if (!respSesion.IsSuccessStatusCode)
            {
                var estado = await ClasificarErrorQrAsync(respSesion, ct);
                if (estado != EstadoQr.SinConexion)
                {
                    _sesiones.Remove(limpio);
                }

                return ResultadoValidacionMesa.Error(estado);
            }

            var sesion = await respSesion.Content.ReadFromJsonAsync<SesionComensalApi>(JsonOpciones, ct);
            if (sesion is null || sesion.SesionMesaId == Guid.Empty || sesion.SesionComensalId == Guid.Empty
                || string.IsNullOrWhiteSpace(sesion.Token))
            {
                return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
            }

            // Nunca aceptar ni reutilizar un token previamente rechazado por el servidor.
            if (_tokensRechazadosHash.Contains(Huella(sesion.Token)))
            {
                return ResultadoValidacionMesa.Error(EstadoQr.Vencido);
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
                SalonId: mesa.SalonId,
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

        if (EsRechazada(contexto))
        {
            return Task.FromResult(EstadoSesionMesa.Vencida);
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

        if (EsRechazada(candidata) || (anterior is not null && _identidadesRechazadas.Contains(anterior)))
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
        // Mantener la clave de carrito y reintentos de la sesión ya iniciada, incluso si
        // se creó con una API anterior sin SalonId. Una nueva sesión tomará el ID actual.
        return candidata with { Sede = mesa.Sede, Salon = mesa.Salon, Numero = mesa.Numero };
    }

    private bool EsRechazada(ContextoMesa contexto)
        => (!string.IsNullOrWhiteSpace(contexto.TokenComensal) && _tokensRechazadosHash.Contains(Huella(contexto.TokenComensal)))
           || (contexto.Identidad is { } id && _identidadesRechazadas.Contains(id));

    private static string Huella(string valor)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));

    private static async Task<EstadoQr> ClasificarErrorQrAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        string? codigo = null;
        try
        {
            var err = await respuesta.Content.ReadFromJsonAsync<ErrorCodigoApi>(JsonOpciones, ct);
            codigo = err?.Codigo?.Trim().ToLowerInvariant();
        }
        catch (JsonException)
        {
        }
        catch (NotSupportedException)
        {
        }

        return ErrorSesionApi.ClasificarQr(respuesta.StatusCode, codigo);
    }

    private static bool EsErrorDeRed(Exception ex, CancellationToken ct)
        => ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested);

    private sealed record AperturaApi(string Token, Guid? ComensalAnterior);
    private sealed record SolicitudQrApi(string Token);
    private sealed record ErrorCodigoApi(string? Codigo);

    private sealed record ValidacionMesaApi(
        string Token,
        Guid SucursalId,
        string Sede,
        Guid MesaId,
        string Salon,
        int Numero,
        DateTimeOffset VenceUtc,
        Guid SalonId = default);

    private sealed record SesionComensalApi(
        Guid SesionMesaId,
        Guid SesionComensalId,
        string Token,
        DateTimeOffset VenceUtc);
}
