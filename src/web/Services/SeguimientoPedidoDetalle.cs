using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Coordina la consulta y el seguimiento automático del detalle de un pedido (<c>PedidoDetalle.razor</c>).
/// <list type="bullet">
/// <item>Cada cambio de pedido (navegación) crea una <b>generación</b> nueva y cancela el <see cref="CancellationTokenSource"/>
/// de la generación anterior. El pedido nuevo se consulta de inmediato, aunque la consulta anterior siga en curso.</item>
/// <item>Solo la generación vigente puede cambiar el detalle, los avisos, el estado de consulta y el seguimiento: una respuesta
/// tardía de un pedido anterior (aunque llegue finalizada, con error o como excepción) se descarta.</item>
/// <item>Dentro de una misma generación, una consulta en curso evita solapar otra (seguimiento o botón manual).</item>
/// <item>Al salir de la pantalla se cancela la consulta pendiente y el seguimiento.</item>
/// </list>
/// </summary>
public sealed class SeguimientoPedidoDetalle : IAsyncDisposable
{
    private readonly Func<Guid, CancellationToken, Task<ResultadoConsultaPedido>> _consultar;
    private readonly Func<CancellationToken, Task> _esperarIntervalo;
    private readonly Func<Task<bool>> _pantallaVisible;
    private readonly Func<Func<Task>, Task> _enHiloUi;
    private readonly object _candado = new();

    private int _generacion;
    private CancellationTokenSource? _cts;
    private Guid _pedidoId;
    private Guid _pedidoEnConsulta;
    private bool _consultaEnCurso;
    private bool _desechado;
    private Task _seguimiento = Task.CompletedTask;

    public SeguimientoPedidoDetalle(
        Func<Guid, CancellationToken, Task<ResultadoConsultaPedido>> consultar,
        Func<CancellationToken, Task>? esperarIntervalo = null,
        Func<Task<bool>>? pantallaVisible = null,
        Func<Func<Task>, Task>? enHiloUi = null)
    {
        _consultar = consultar;
        _esperarIntervalo = esperarIntervalo ?? (ct => Task.Delay(EnvioPedidoState.IntervaloSeguimiento, ct));
        _pantallaVisible = pantallaVisible ?? (() => Task.FromResult(true));
        _enHiloUi = enHiloUi ?? (accion => accion());
    }

    /// <summary>Se dispara (en el hilo de UI) cuando cambia el estado visible de la generación vigente.</summary>
    public event Action? Cambio;

    public Guid PedidoId => _pedidoId;
    public int Generacion => _generacion;
    public PedidoDto? Pedido { get; private set; }
    public EstadoConsulta? Estado { get; private set; }
    public string? MensajeSesion { get; private set; }
    public bool SinConexion { get; private set; }
    public bool RespuestaInvalida { get; private set; }
    public DateTime? Actualizado { get; private set; }

    /// <summary>True mientras el seguimiento automático de la generación vigente sigue en marcha.</summary>
    public bool SeguimientoActivo { get; private set; }

    /// <summary>Tarea del bucle de seguimiento vigente (para pruebas y diagnóstico).</summary>
    public Task Seguimiento => _seguimiento;

    /// <summary>
    /// Abre un pedido (primera carga o cambio de pedido): cancela la generación anterior, limpia la pantalla y consulta
    /// el nuevo pedido de inmediato. Devuelve cuando termina la primera consulta del pedido nuevo.
    /// </summary>
    public async Task CambiarPedidoAsync(Guid pedidoId)
    {
        int generacion;
        CancellationTokenSource cts;
        lock (_candado)
        {
            if (_desechado)
            {
                return;
            }

            CancelarActualSinBloqueo();
            generacion = ++_generacion;
            cts = _cts = new CancellationTokenSource();
            _pedidoId = pedidoId;
            _pedidoEnConsulta = pedidoId;
            _consultaEnCurso = false;
        }

        Pedido = null;
        Estado = null;
        MensajeSesion = null;
        SinConexion = false;
        RespuestaInvalida = false;
        Actualizado = null;
        SeguimientoActivo = false;
        Notificar();

        await ConsultarGeneracionAsync(generacion, cts.Token);

        lock (_candado)
        {
            if (!EsVigenteSinBloqueo(generacion) || !DebeSeguir())
            {
                return;
            }

            SeguimientoActivo = true;
            _seguimiento = SeguirAsync(generacion, cts.Token);
        }
    }

    /// <summary>Consulta manual («Actualizar ahora» / «Volver a consultar») o ciclo del seguimiento del pedido vigente.</summary>
    public Task ConsultarAsync()
    {
        int generacion;
        CancellationToken ct;
        lock (_candado)
        {
            if (_desechado || _cts is null)
            {
                return Task.CompletedTask;
            }

            generacion = _generacion;
            ct = _cts.Token;
        }

        return ConsultarGeneracionAsync(generacion, ct);
    }

    private async Task ConsultarGeneracionAsync(int generacion, CancellationToken ct)
    {
        lock (_candado)
        {
            // Solo se evita solapar consultas de la MISMA generación; un pedido nuevo nunca queda bloqueado por el anterior.
            if (!EsVigenteSinBloqueo(generacion) || _consultaEnCurso)
            {
                return;
            }

            _consultaEnCurso = true;
        }

        var pedidoConsultado = _pedidoEnConsulta;

        ResultadoConsultaPedido? resultado = null;
        var cancelada = false;
        try
        {
            resultado = await _consultar(pedidoConsultado, ct);
        }
        catch (OperationCanceledException)
        {
            cancelada = true;
        }
        catch (Exception)
        {
            // Ninguna falla de la consulta debe romper la pantalla: se trata como respuesta no actualizable y se puede reintentar.
            resultado = new ResultadoConsultaPedido(EstadoConsulta.RespuestaInvalida, Mensaje: EnvioPedidoState.MensajeConsultaInvalida);
        }

        await _enHiloUi(() =>
        {
            lock (_candado)
            {
                if (!EsVigenteSinBloqueo(generacion))
                {
                    return Task.CompletedTask; // respuesta tardía de un pedido anterior o de una pantalla cerrada: se descarta
                }

                _consultaEnCurso = false;
                if (cancelada || resultado is null)
                {
                    return Task.CompletedTask;
                }

                Estado = resultado.Estado;
                MensajeSesion = resultado.Mensaje;
                SinConexion = resultado.Estado == EstadoConsulta.SinConexion;
                RespuestaInvalida = resultado.Estado == EstadoConsulta.RespuestaInvalida;
                if (resultado.Estado == EstadoConsulta.SesionInvalida)
                {
                    Pedido = null;
                    SeguimientoActivo = false;
                    _cts?.Cancel();
                }
                else if (resultado.Pedido is not null)
                {
                    Pedido = resultado.Pedido;
                    Actualizado = DateTime.Now;
                }

                if (!DebeSeguir())
                {
                    SeguimientoActivo = false;
                }
            }

            Notificar();
            return Task.CompletedTask;
        });
    }

    private async Task SeguirAsync(int generacion, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            lock (_candado)
            {
                if (!EsVigenteSinBloqueo(generacion) || !DebeSeguir())
                {
                    return;
                }
            }

            try
            {
                await _esperarIntervalo(ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            bool visible;
            try
            {
                visible = await _pantallaVisible();
            }
            catch (Exception)
            {
                visible = true;
            }

            if (visible)
            {
                await ConsultarGeneracionAsync(generacion, ct);
            }
        }
    }

    private bool DebeSeguir()
        => Estado is not EstadoConsulta.NoEncontrado and not EstadoConsulta.SesionInvalida && Pedido is not { EsFinal: true };

    private bool EsVigenteSinBloqueo(int generacion) => !_desechado && generacion == _generacion;

    private void CancelarActualSinBloqueo()
    {
        if (_cts is null)
        {
            return;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _cts.Dispose();
        _cts = null;
    }

    private void Notificar() => Cambio?.Invoke();

    /// <summary>Sale de la pantalla: cancela la consulta pendiente y el seguimiento; cualquier respuesta tardía se descarta.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_candado)
        {
            _desechado = true;
            _generacion++;
            SeguimientoActivo = false;
            CancelarActualSinBloqueo();
        }

        return ValueTask.CompletedTask;
    }
}
