using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Contexto de la mesa validada, conservado entre pantallas y recargas de la sesión del navegador.</summary>
public sealed class MesaState(ISesionAlmacen almacen, TimeProvider? reloj = null)
{
    public const string Clave = "sisweb.mesa";

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private bool _iniciado;

    public ContextoMesa? Contexto { get; private set; }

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
        var json = await almacen.LeerAsync(Clave);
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

        OnChange?.Invoke();
    }

    public async Task EstablecerAsync(ContextoMesa contexto)
    {
        Contexto = contexto;
        await almacen.GuardarAsync(Clave, JsonSerializer.Serialize(contexto));
        OnChange?.Invoke();
    }

    public async Task LimpiarAsync()
    {
        Contexto = null;
        await almacen.EliminarAsync(Clave);
        OnChange?.Invoke();
    }

    /// <summary>Avisa a la interfaz para que vuelva a evaluar <see cref="SesionVigente"/>.</summary>
    public void Revisar() => OnChange?.Invoke();
}
