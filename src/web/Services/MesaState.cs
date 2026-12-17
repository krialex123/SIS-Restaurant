using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Contexto de la mesa validada (mesa + sesión de atención + comensal), conservado entre pantallas y recargas de la sesión
/// del navegador. Si el almacenamiento falla, el contexto se conserva en memoria mientras la pestaña siga abierta.
/// </summary>
public sealed class MesaState(ISesionAlmacen almacen, TimeProvider? reloj = null)
{
    public const string Clave = "sisweb.mesa";

    /// <summary>Última identidad (sesión de mesa + comensal) por QR escaneado en este navegador.</summary>
    public const string ClaveIdentidades = "sisweb.identidades";

    private readonly Dictionary<string, IdentidadComensal> _identidades = new(StringComparer.Ordinal);

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private bool _iniciado;

    public ContextoMesa? Contexto { get; private set; }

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
            : Contexto is { } c && c.Token == limpio ? c.Identidad : null;
    }

    public async Task EstablecerAsync(ContextoMesa contexto)
    {
        Contexto = contexto;
        var ok = await almacen.IntentarGuardarAsync(Clave, JsonSerializer.Serialize(contexto));
        if (contexto.Identidad is { } identidad)
        {
            _identidades[contexto.Token.Trim().ToLowerInvariant()] = identidad;
            ok &= await almacen.IntentarGuardarAsync(ClaveIdentidades, JsonSerializer.Serialize(_identidades));
        }

        PersistenciaFallida = !ok;
        OnChange?.Invoke();
    }

    public async Task LimpiarAsync()
    {
        Contexto = null;
        PersistenciaFallida = !await almacen.IntentarEliminarAsync(Clave);
        OnChange?.Invoke();
    }

    /// <summary>
    /// SOLO DEMO: hace vencer la sesión del celular ahora mismo (para probar el aviso de «sesión vencida» sin esperar).
    /// </summary>
    public Task VencerSesionDemoAsync()
        => Contexto is { } c ? EstablecerAsync(c with { VenceUtc = _reloj.GetUtcNow().AddSeconds(-1) }) : Task.CompletedTask;

    /// <summary>Avisa a la interfaz para que vuelva a evaluar <see cref="SesionVigente"/>.</summary>
    public void Revisar() => OnChange?.Invoke();
}
