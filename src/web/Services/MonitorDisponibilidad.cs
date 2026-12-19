using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Canal de avisos de disponibilidad (puerto). Un adaptador real escucharía SignalR o Server-Sent Events del backend; hoy lo
/// implementa <see cref="BloqueosProductoDemo"/> dentro del navegador.
/// </summary>
public interface INotificadorDisponibilidad
{
    /// <summary>Se dispara con la sede cuyos productos cambiaron.</summary>
    event Action<Guid>? DisponibilidadCambiada;
}

/// <summary>
/// Mantiene la disponibilidad de la carta al día sin recargar la página (revisión del PR #32):
/// <list type="bullet">
/// <item>Escucha el canal de avisos (<see cref="INotificadorDisponibilidad"/>) y revalida en cuanto llega uno.</item>
/// <item>Como respaldo, consulta cada <see cref="Intervalo"/> solo con la pestaña visible y sin un envío en curso.</item>
/// <item>La consulta es silenciosa: no muestra «Revisando la carta…» ni bloquea la confirmación; si falla, no cambia nada.</item>
/// <item>Si un plato del carrito deja de estar disponible, avisa con <see cref="CarritoAfectado"/>.</item>
/// </list>
/// Libera el temporizador y la suscripción con <see cref="DisposeAsync"/>.
/// </summary>
public sealed class MonitorDisponibilidad : IAsyncDisposable
{
    public static readonly TimeSpan IntervaloPorDefecto = TimeSpan.FromSeconds(20);

    private readonly RevalidacionCartaState _revalidacion;
    private readonly CarritoState _carrito;
    private readonly INotificadorDisponibilidad? _notificador;
    private readonly TimeProvider _reloj;
    private CancellationTokenSource? _cts;
    private Task? _ciclo;
    private bool _revisando;
    private bool _liberado;

    public MonitorDisponibilidad(RevalidacionCartaState revalidacion, CarritoState carrito, TimeSpan? intervalo = null,
        INotificadorDisponibilidad? notificador = null, TimeProvider? reloj = null)
    {
        _revalidacion = revalidacion;
        _carrito = carrito;
        _notificador = notificador;
        _reloj = reloj ?? TimeProvider.System;
        Intervalo = intervalo is { } i && i > TimeSpan.Zero ? i : IntervaloPorDefecto;
        if (_notificador is not null)
        {
            _notificador.DisponibilidadCambiada += AlCambiar;
        }
    }

    public TimeSpan Intervalo { get; }

    /// <summary>Sede vigilada. Null si está detenido.</summary>
    public Guid? SucursalId { get; private set; }

    public bool Activo => _ciclo is { IsCompleted: false };

    /// <summary>Devuelve false para pausar la consulta periódica (pestaña oculta). Por defecto, siempre visible.</summary>
    public Func<ValueTask<bool>>? PantallaVisible { get; set; }

    /// <summary>Devuelve true mientras no conviene consultar (por ejemplo, durante el envío de un pedido).</summary>
    public Func<bool>? Pausado { get; set; }

    /// <summary>Platos del carrito que acaban de quedar no disponibles.</summary>
    public event Action<IReadOnlyList<ItemCarrito>>? CarritoAfectado;

    /// <summary>Empieza (o cambia) la vigilancia de una sede. Llamarlo de nuevo con la misma sede no hace nada.</summary>
    public void Iniciar(Guid sucursalId)
    {
        if (_liberado || (SucursalId == sucursalId && Activo))
        {
            return;
        }

        Detener();
        SucursalId = sucursalId;
        _cts = new CancellationTokenSource();
        _ciclo = CicloAsync(_cts.Token);
    }

    public void Detener()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _ciclo = null;
        SucursalId = null;
    }

    /// <summary>Revalida ahora (sin caché ni indicador visual). Devuelve true si la carta se leyó.</summary>
    public async Task<bool> RevisarAhoraAsync(CancellationToken ct = default)
    {
        if (SucursalId is not { } sucursal || _revisando || Pausado?.Invoke() == true)
        {
            return false;
        }

        _revisando = true;
        try
        {
            var disponiblesAntes = _carrito.Items.Where(i => i.Producto.Disponible).Select(i => i.Clave).ToHashSet();
            var ok = await _revalidacion.RevalidarEnSegundoPlanAsync(sucursal, ct);
            if (ok)
            {
                var afectados = _carrito.Items.Where(i => !i.Producto.Disponible && disponiblesAntes.Contains(i.Clave)).ToList();
                if (afectados.Count > 0)
                {
                    CarritoAfectado?.Invoke(afectados);
                }
            }

            return ok;
        }
        finally
        {
            _revisando = false;
        }
    }

    private async Task CicloAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Intervalo, _reloj, ct);
                if (_revalidacion.Estado == EstadoCarta.SesionInvalida)
                {
                    Detener();
                    return;
                }

                if (PantallaVisible is null || await PantallaVisible())
                {
                    await RevisarAhoraAsync(ct);
                    if (_revalidacion.Estado == EstadoCarta.SesionInvalida)
                    {
                        Detener();
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void AlCambiar(Guid sucursalId)
    {
        if (sucursalId == SucursalId)
        {
            _ = RevisarAhoraAsync();
        }
    }

    public ValueTask DisposeAsync()
    {
        _liberado = true;
        if (_notificador is not null)
        {
            _notificador.DisponibilidadCambiada -= AlCambiar;
        }

        Detener();
        return ValueTask.CompletedTask;
    }
}
