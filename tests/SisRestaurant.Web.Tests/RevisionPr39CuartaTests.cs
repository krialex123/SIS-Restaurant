using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>
/// Regresión de la observación posterior a la 3.ª revisión del PR #39: cambio rápido entre pedidos en el detalle.
/// Ejercita el coordinador real que usa <c>PedidoDetalle.razor</c> (<see cref="SeguimientoPedidoDetalle"/>) de forma
/// determinista: la consulta de A se demora con <see cref="TaskCompletionSource"/> y el intervalo de seguimiento se
/// controla desde la prueba, sin timers reales.
/// </summary>
public class RevisionPr39CuartaTests
{
    private static readonly Guid IdA = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid IdB = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");

    private static PedidoDto Pedido(Guid id, string numero, EstadoPedido estado, EstadoPago pago = EstadoPago.PendienteEnCaja) => new(
        id, numero, Guid.NewGuid(), "Sede Centro", 5, DateTimeOffset.UtcNow, "PEN", 25m, "caja", estado, pago, null, null, []);

    /// <summary>Reloj de seguimiento controlado: cada llamada espera a que la prueba libere un ciclo.</summary>
    private sealed class RelojSeguimiento
    {
        private readonly Queue<TaskCompletionSource> _esperas = new();
        private readonly SemaphoreSlim _llego = new(0);
        public int CiclosIniciados { get; private set; }

        public Task EsperarAsync(CancellationToken ct)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled(ct));
            lock (_esperas) { _esperas.Enqueue(tcs); }
            CiclosIniciados++;
            _llego.Release();
            return tcs.Task;
        }

        /// <summary>Libera el siguiente ciclo de espera del seguimiento.</summary>
        public async Task AvanzarAsync()
        {
            Assert.True(await _llego.WaitAsync(TimeSpan.FromSeconds(5)), "El seguimiento no estaba esperando un ciclo.");
            TaskCompletionSource tcs;
            lock (_esperas) { tcs = _esperas.Dequeue(); }
            tcs.TrySetResult();
        }
    }

    private sealed class ServidorFalso
    {
        public int Gets;
        public int Posts { get; set; } // el coordinador nunca envía; se cuenta por si algún flujo lo hiciera
        public readonly Dictionary<Guid, Queue<Func<CancellationToken, Task<ResultadoConsultaPedido>>>> Respuestas = [];
        public readonly List<Guid> Consultados = [];
        public readonly List<CancellationToken> Tokens = [];

        public void Encolar(Guid id, Func<CancellationToken, Task<ResultadoConsultaPedido>> r)
        {
            if (!Respuestas.TryGetValue(id, out var q)) { Respuestas[id] = q = new(); }
            q.Enqueue(r);
        }

        public void EncolarPedido(Guid id, PedidoDto p) => Encolar(id, _ => Task.FromResult(new ResultadoConsultaPedido(EstadoConsulta.Encontrado, p)));

        public Task<ResultadoConsultaPedido> ConsultarAsync(Guid id, CancellationToken ct)
        {
            Gets++;
            Consultados.Add(id);
            Tokens.Add(ct);
            var q = Respuestas[id];
            return q.Dequeue()(ct);
        }
    }

    [Theory]
    [InlineData(EstadoPedido.Finalizado)]
    [InlineData(EstadoPedido.Cancelado)]
    public async Task CambioRapido_ALlegaFinalizadoTrasAbrirB_BSeConsultaDeInmediatoYSigueActualizandose(EstadoPedido estadoFinalA)
    {
        var servidor = new ServidorFalso();
        var reloj = new RelojSeguimiento();
        var respuestaA = new TaskCompletionSource<ResultadoConsultaPedido>(TaskCreationOptions.RunContinuationsAsynchronously);
        servidor.Encolar(IdA, _ => respuestaA.Task); // A demorada
        servidor.EncolarPedido(IdB, Pedido(IdB, "QR-B", EstadoPedido.Aceptado));
        servidor.EncolarPedido(IdB, Pedido(IdB, "QR-B", EstadoPedido.EnPreparacion));
        servidor.EncolarPedido(IdB, Pedido(IdB, "QR-B", EstadoPedido.Listo));

        await using var seg = new SeguimientoPedidoDetalle(servidor.ConsultarAsync, reloj.EsperarAsync);

        var abrirA = seg.CambiarPedidoAsync(IdA); // consulta de A en curso
        Assert.False(abrirA.IsCompleted);

        var abrirB = seg.CambiarPedidoAsync(IdB); // abrir B mientras A sigue en curso
        await abrirB.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(IdB, servidor.Consultados[^1]); // B se consultó de inmediato
        Assert.Equal(IdB, seg.Pedido!.Id);
        Assert.Equal("QR-B", seg.Pedido.Numero);
        Assert.True(seg.SeguimientoActivo);
        Assert.True(servidor.Tokens[0].IsCancellationRequested); // la consulta de A quedó cancelada

        // Llega tarde la respuesta de A, ya finalizada/cancelada.
        respuestaA.SetResult(new ResultadoConsultaPedido(EstadoConsulta.Encontrado, Pedido(IdA, "QR-A", estadoFinalA, EstadoPago.Pagado)));
        await abrirA.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(IdB, seg.Pedido!.Id);
        Assert.Equal("QR-B", seg.Pedido.Numero);
        Assert.Equal(EstadoPedido.Aceptado, seg.Pedido.Estado);
        Assert.Equal(EstadoConsulta.Encontrado, seg.Estado);
        Assert.True(seg.SeguimientoActivo); // el seguimiento de B no se detiene por A finalizado

        // B sigue actualizándose con polls posteriores.
        await reloj.AvanzarAsync();
        await EsperarAsync(() => seg.Pedido?.Estado == EstadoPedido.EnPreparacion);
        await reloj.AvanzarAsync();
        await EsperarAsync(() => seg.Pedido?.Estado == EstadoPedido.Listo);
        Assert.Equal(IdB, seg.Pedido!.Id);
        Assert.DoesNotContain(servidor.Consultados.Skip(1), id => id == IdA);
        Assert.Equal(0, servidor.Posts); // solo GET, ningún reenvío
    }

    public enum FalloA { Error, RespuestaInvalida, Excepcion }

    [Theory]
    [InlineData(FalloA.Error)]
    [InlineData(FalloA.RespuestaInvalida)]
    [InlineData(FalloA.Excepcion)]
    public async Task CambioRapido_ALlegaConFalloTrasAbrirB_BNoMuestraErrorDeAYSigueActualizandose(FalloA fallo)
    {
        var servidor = new ServidorFalso();
        var reloj = new RelojSeguimiento();
        var respuestaA = new TaskCompletionSource<ResultadoConsultaPedido>(TaskCreationOptions.RunContinuationsAsynchronously);
        servidor.Encolar(IdA, _ => respuestaA.Task);
        servidor.EncolarPedido(IdB, Pedido(IdB, "QR-B", EstadoPedido.Aceptado));
        servidor.EncolarPedido(IdB, Pedido(IdB, "QR-B", EstadoPedido.EnPreparacion));

        await using var seg = new SeguimientoPedidoDetalle(servidor.ConsultarAsync, reloj.EsperarAsync);
        var abrirA = seg.CambiarPedidoAsync(IdA);
        await seg.CambiarPedidoAsync(IdB).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(IdB, seg.Pedido!.Id);

        switch (fallo)
        {
            case FalloA.Error:
                respuestaA.SetResult(new ResultadoConsultaPedido(EstadoConsulta.SesionInvalida, Mensaje: "Tu sesión ya venció."));
                break;
            case FalloA.RespuestaInvalida:
                respuestaA.SetResult(new ResultadoConsultaPedido(EstadoConsulta.RespuestaInvalida, Mensaje: EnvioPedidoState.MensajeConsultaInvalida));
                break;
            default:
                respuestaA.SetException(new InvalidOperationException("fallo tardío de A"));
                break;
        }

        await abrirA.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(IdB, seg.Pedido!.Id);
        Assert.Equal(EstadoPedido.Aceptado, seg.Pedido.Estado);
        Assert.Equal(EstadoConsulta.Encontrado, seg.Estado); // no muestra el error/aviso de A
        Assert.False(seg.RespuestaInvalida);
        Assert.Null(seg.MensajeSesion);
        Assert.True(seg.SeguimientoActivo);

        await reloj.AvanzarAsync();
        await EsperarAsync(() => seg.Pedido?.Estado == EstadoPedido.EnPreparacion);
        Assert.Equal(IdB, seg.Pedido!.Id);
        Assert.Equal(0, servidor.Posts);
    }

    [Fact]
    public async Task SalirDeLaPantalla_CancelaConsultaPendienteYDescartaRespuestaTardia()
    {
        var servidor = new ServidorFalso();
        var reloj = new RelojSeguimiento();
        var respuestaA = new TaskCompletionSource<ResultadoConsultaPedido>(TaskCreationOptions.RunContinuationsAsynchronously);
        servidor.Encolar(IdA, _ => respuestaA.Task);

        var seg = new SeguimientoPedidoDetalle(servidor.ConsultarAsync, reloj.EsperarAsync);
        var abrirA = seg.CambiarPedidoAsync(IdA);
        Assert.False(abrirA.IsCompleted);

        await seg.DisposeAsync();
        Assert.True(servidor.Tokens[0].IsCancellationRequested);

        respuestaA.SetResult(new ResultadoConsultaPedido(EstadoConsulta.Encontrado, Pedido(IdA, "QR-A", EstadoPedido.Aceptado)));
        await abrirA.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(seg.Pedido); // la respuesta tardía no modifica una pantalla cerrada
        Assert.False(seg.SeguimientoActivo);
        Assert.Equal(0, servidor.Posts);
    }

    [Fact]
    public async Task ConsultaQueIgnoraCancelacion_SiFallaTarde_NoAfectaAlPedidoVigente()
    {
        var servidor = new ServidorFalso();
        var reloj = new RelojSeguimiento();
        var respuestaA = new TaskCompletionSource<ResultadoConsultaPedido>(TaskCreationOptions.RunContinuationsAsynchronously);
        servidor.Encolar(IdA, _ => respuestaA.Task);
        servidor.EncolarPedido(IdB, Pedido(IdB, "QR-B", EstadoPedido.Aceptado));

        await using var seg = new SeguimientoPedidoDetalle(servidor.ConsultarAsync, reloj.EsperarAsync);
        var abrirA = seg.CambiarPedidoAsync(IdA);
        await seg.CambiarPedidoAsync(IdB);
        respuestaA.SetCanceled(); // A termina cancelada tarde
        await abrirA.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(IdB, seg.Pedido!.Id);
        Assert.Equal(EstadoConsulta.Encontrado, seg.Estado);
        Assert.True(seg.SeguimientoActivo);
    }

    [Fact]
    public void PedidoDetalle_UsaElCoordinadorYCancelaAlSalir()
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "POS-CAFETERIA-G.slnx"))) { raiz = raiz.Parent; }
        var texto = File.ReadAllText(Path.Combine(raiz!.FullName, "src", "web", "Pages", "PedidoDetalle.razor"));
        Assert.Contains("SeguimientoPedidoDetalle", texto);
        Assert.Contains("Seg.CambiarPedidoAsync(Id)", texto);
        Assert.Contains("Seg.DisposeAsync()", texto);
        Assert.DoesNotContain("_consultando", texto);
    }

    private static async Task EsperarAsync(Func<bool> condicion)
    {
        var limite = DateTime.UtcNow.AddSeconds(5);
        while (!condicion())
        {
            if (DateTime.UtcNow > limite) { Assert.Fail("No se cumplió la condición esperada a tiempo."); }
            await Task.Delay(10);
        }
    }
}
