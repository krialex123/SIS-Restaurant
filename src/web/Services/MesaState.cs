using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Contexto de la mesa validada (mesa + sesión de atención + comensal), conservado entre pantallas y recargas de la sesión
/// del navegador. Si el almacenamiento falla, el contexto se conserva en memoria mientras la pestaña siga abierta.
/// </summary>
public sealed class MesaState(ISesionAlmacen almacen, TimeProvider? reloj = null, IAlmacenLocal? almacenLocal = null)
{
    public const string Clave = "sisweb.mesa";

    /// <summary>Última identidad (sesión de mesa + comensal) por QR escaneado en esta pestaña (sessionStorage).</summary>
    public const string ClaveIdentidades = "sisweb.identidades";

    /// <summary>
    /// Identidad mínima (solo IDs + vencimiento, sin datos sensibles) en localStorage para recuperar al mismo comensal si
    /// cierra y reabre el navegador mientras la atención sigue abierta. Las entradas vencidas se purgan automáticamente.
    /// </summary>
    public const string ClaveIdentidadesLocal = "sisweb.recuperacion.identidades";

    private sealed record IdentidadLocal(Guid SesionMesaId, Guid SesionComensalId, DateTimeOffset VenceUtc);

    /// <summary>Resumen no reversible del token para indexar identidades en localStorage sin guardar el token del QR en claro.</summary>
    private static string ClaveTokenLocal(string tokenLimpio)
        => "h:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(tokenLimpio)))[..16];

    private readonly Dictionary<string, IdentidadComensal> _identidades = new(StringComparer.Ordinal);

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private bool _iniciado;

    public ContextoMesa? Contexto { get; private set; }

    /// <summary>Último motivo por el que el servidor invalidó la sesión (401/403/410), conservado para mostrar el mensaje diferenciado tras limpiar Contexto.</summary>
    public EstadoSesionMesa? UltimaInvalidacion { get; private set; }

    /// <summary>Mensaje diferenciado de la última invalidación informada por el servidor.</summary>
    public string? MensajeInvalidacion { get; private set; }

    /// <summary>True si la última lectura o escritura del contexto en sessionStorage falló.</summary>
    public bool PersistenciaFallida { get; private set; }

    /// <summary>Hay mesa y su sesión no venció. Sin esto no se permite enviar (ni confirmar la demo).</summary>
    public bool SesionVigente => Contexto is { } c && c.Vigente(_reloj.GetUtcNow());

    public TimeSpan TiempoRestante => Contexto is { } c && c.VenceUtc > _reloj.GetUtcNow()
        ? c.VenceUtc - _reloj.GetUtcNow()
        : TimeSpan.Zero;

    public event Action? OnChange;

    public async Task InicializarAsync()
    {
        if (_iniciado)
        {
            return;
        }

        _iniciado = true;
        var (ok, json) = await almacen.IntentarLeerAsync(Clave);
        PersistenciaFallida = !ok;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                // Un contexto incompleto (p. ej. guardado por la Fase 1, sin sede) obliga a escanear de nuevo.
                Contexto = JsonSerializer.Deserialize<ContextoMesa>(json) is { EsCompleto: true } guardado ? guardado : null;
            }
            catch (JsonException)
            {
                Contexto = null;
            }
        }

        var (_, identidades) = await almacen.IntentarLeerAsync(ClaveIdentidades);
        if (!string.IsNullOrWhiteSpace(identidades))
        {
            try
            {
                foreach (var (token, identidad) in JsonSerializer.Deserialize<Dictionary<string, IdentidadComensal>>(identidades) ?? [])
                {
                    _identidades.TryAdd(token, identidad);
                }
            }
            catch (JsonException)
            {
                // Datos alterados: se emitirá un comensal nuevo al escanear.
            }
        }

        if (almacenLocal is not null)
        {
            var (okLocal, localesJson) = await almacenLocal.IntentarLeerAsync(ClaveIdentidadesLocal);
            if (okLocal && !string.IsNullOrWhiteSpace(localesJson))
            {
                try
                {
                    var ahora = _reloj.GetUtcNow();
                    var locales = JsonSerializer.Deserialize<Dictionary<string, IdentidadLocal>>(localesJson) ?? [];
                    var vigentes = locales.Where(kv => kv.Value.VenceUtc > ahora)
                        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                    foreach (var (token, idLocal) in vigentes)
                    {
                        _identidades.TryAdd(token, new IdentidadComensal(idLocal.SesionMesaId, idLocal.SesionComensalId));
                    }

                    if (vigentes.Count != locales.Count)
                    {
                        await GuardarIdentidadesLocalesAsync(vigentes);
                    }
                }
                catch (JsonException)
                {
                    await almacenLocal.IntentarEliminarAsync(ClaveIdentidadesLocal);
                }
            }
        }

        OnChange?.Invoke();
    }

    /// <summary>
    /// Identidad que este celular tenía en la mesa de ese QR. Se envía al volver a escanear: si la atención sigue abierta, el
    /// servidor conserva el mismo comensal (aunque entretanto se haya escaneado otra mesa).
    /// </summary>
    public IdentidadComensal? IdentidadPara(string? token)
    {
        var limpio = token?.Trim().ToLowerInvariant() ?? "";
        return _identidades.TryGetValue(limpio, out var identidad) ? identidad
            : _identidades.TryGetValue(ClaveTokenLocal(limpio), out var porHash) ? porHash
            : Contexto is { } c && c.Token == limpio ? c.Identidad : null;
    }

    public async Task EstablecerAsync(ContextoMesa contexto)
    {
        UltimaInvalidacion = null;
        MensajeInvalidacion = null;
        Contexto = contexto;
        var ok = await almacen.IntentarGuardarAsync(Clave, JsonSerializer.Serialize(contexto));
        if (contexto.Identidad is { } identidad)
        {
            var tokenLimpio = contexto.Token.Trim().ToLowerInvariant();
            _identidades[tokenLimpio] = identidad;
            ok &= await almacen.IntentarGuardarAsync(ClaveIdentidades, JsonSerializer.Serialize(_identidades));
            await ActualizarIdentidadLocalAsync(tokenLimpio, identidad, contexto.VenceUtc);
        }

        PersistenciaFallida = !ok;
        OnChange?.Invoke();
    }

    public async Task LimpiarAsync()
    {
        Contexto = null;
        UltimaInvalidacion = null;
        MensajeInvalidacion = null;
        PersistenciaFallida = !await almacen.IntentarEliminarAsync(Clave);
        OnChange?.Invoke();
    }

    /// <summary>
    /// Limpia inmediatamente la sesión de memoria y de sessionStorage/localStorage cuando la API informa que dejó de estar
    /// autorizada (401/403/410), conservando solo el motivo diferenciado para informar al cliente y ofrecer reescanear.
    /// </summary>
    public async Task InvalidarSesionActualAsync(EstadoSesionMesa motivo, string mensaje, string? tokenQr = null)
    {
        var tokenLimpio = (tokenQr ?? Contexto?.Token)?.Trim().ToLowerInvariant();
        Contexto = null;
        UltimaInvalidacion = motivo;
        MensajeInvalidacion = mensaje;

        var ok = await almacen.IntentarEliminarAsync(Clave);
        if (!string.IsNullOrWhiteSpace(tokenLimpio))
        {
            var quitado = _identidades.Remove(tokenLimpio) | _identidades.Remove(ClaveTokenLocal(tokenLimpio));
            if (quitado)
            {
                ok &= _identidades.Count == 0
                    ? await almacen.IntentarEliminarAsync(ClaveIdentidades)
                    : await almacen.IntentarGuardarAsync(ClaveIdentidades, JsonSerializer.Serialize(_identidades));
            }

            await EliminarIdentidadLocalAsync(tokenLimpio);
        }

        PersistenciaFallida = !ok;
        OnChange?.Invoke();
    }

    private async Task EliminarIdentidadLocalAsync(string tokenLimpio)
    {
        if (almacenLocal is null)
        {
            return;
        }

        var (ok, json) = await almacenLocal.IntentarLeerAsync(ClaveIdentidadesLocal);
        if (!ok || string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            var mapa = JsonSerializer.Deserialize<Dictionary<string, IdentidadLocal>>(json) ?? [];
            if (mapa.Remove(tokenLimpio) | mapa.Remove(ClaveTokenLocal(tokenLimpio)))
            {
                await GuardarIdentidadesLocalesAsync(mapa);
            }
        }
        catch (JsonException)
        {
            await almacenLocal.IntentarEliminarAsync(ClaveIdentidadesLocal);
        }
    }

    /// <summary>
    /// SOLO DEMO: hace vencer la sesión del celular ahora mismo (para probar el aviso de «sesión vencida» sin esperar).
    /// </summary>
    public Task VencerSesionDemoAsync()
        => Contexto is { } c ? EstablecerAsync(c with { VenceUtc = _reloj.GetUtcNow().AddSeconds(-1) }) : Task.CompletedTask;

    /// <summary>Avisa a la interfaz para que vuelva a evaluar <see cref="SesionVigente"/>.</summary>
    public void Revisar() => OnChange?.Invoke();

    private async Task ActualizarIdentidadLocalAsync(string tokenLimpio, IdentidadComensal identidad, DateTimeOffset venceUtc)
    {
        if (almacenLocal is null)
        {
            return;
        }

        var ahora = _reloj.GetUtcNow();
        Dictionary<string, IdentidadLocal> mapa = [];
        var (ok, json) = await almacenLocal.IntentarLeerAsync(ClaveIdentidadesLocal);
        if (ok && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                mapa = (JsonSerializer.Deserialize<Dictionary<string, IdentidadLocal>>(json) ?? [])
                    .Where(kv => kv.Value.VenceUtc > ahora)
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            }
            catch (JsonException)
            {
                mapa = [];
            }
        }

        if (venceUtc > ahora)
        {
            mapa.Remove(tokenLimpio);
            mapa[ClaveTokenLocal(tokenLimpio)] = new IdentidadLocal(identidad.SesionMesaId, identidad.SesionComensalId, venceUtc);
        }
        else
        {
            mapa.Remove(tokenLimpio);
        }

        await GuardarIdentidadesLocalesAsync(mapa);
    }

    private Task GuardarIdentidadesLocalesAsync(Dictionary<string, IdentidadLocal> mapa)
        => almacenLocal is null
            ? Task.CompletedTask
            : mapa.Count == 0
                ? almacenLocal.IntentarEliminarAsync(ClaveIdentidadesLocal)
                : almacenLocal.IntentarGuardarAsync(ClaveIdentidadesLocal, JsonSerializer.Serialize(mapa));
}
