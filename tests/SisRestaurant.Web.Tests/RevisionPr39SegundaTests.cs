using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>
/// Pruebas automatizadas de la 2.ª revisión técnica del PR #39:
/// (1) Bloqueo de reintentos manuales y automáticos al cambiar de mesa/atención/comensal + 0 POST + dispositivo compartido;
/// (2) Respuesta 200/201 vacía, malformada o sin ID válido conservando carrito, cuerpo y misma Idempotency-Key hasta recuperar;
/// (3) Listado «Mis pedidos» distinguiendo [] válido de respuestas vacías/null/malformadas o con registros nulos/sin ID;
/// (4) Ciclo de vida de _listadosEnCurso: respuesta síncrona inmediata, cancelación independiente de solicitantes y limpieza tras error/cancelación.
/// </summary>
public class RevisionPr39SegundaTests
{
    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);
    private static readonly Guid SucursalCentro = Guid.Parse("550e8400-e29b-41d4-a716-446655440001");
    private static readonly Guid Mesa05Id = Guid.Parse("550e8400-e29b-41d4-a717-000000000005");
    private static readonly Guid Mesa08Id = Guid.Parse("550e8400-e29b-41d4-a717-000000000008");
    private static readonly Guid CatPlatos = Guid.Parse("550e8400-e29b-41d4-a716-446655440010");
    private static readonly Guid ProdLomo = Guid.Parse("550e8400-e29b-41d4-a716-446655440011");
    private const string QrMesa05 = "5555555555555555555555555555555555555555555555555555555555555555";
    private const string QrMesa08 = "8888888888888888888888888888888888888888888888888888888888888888";

    // ==================== PUNTO 1: CAMBIO DE MESA 5 -> 8 Y DISPOSITIVO COMPARTIDO ====================

    [Theory]
    [InlineData(false)] // (a) el pedido original nunca llegó al servidor
    [InlineData(true)]  // (b) el pedido original sí se registró en el servidor y perdió la respuesta
    public async Task CambioDeMesa5AMesa8ConSesionAnteriorVigente_BloqueaReintentoManualYAutomatico_ConCeroPost(
        bool registradoAntesDeCaida)
    {
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var almacen = new SesionAlmacenMemoria();
        var local = new AlmacenLocalMemoria();
        var postsEnServidor = 0;
        var pedidosRegistradosEnMesa5 = 0;

        var api = new ManejadorFalso(req =>
        {
            var ruta = req.RequestUri!.AbsolutePath;
            if (ruta == "/api/v1/public/mesa/validar")
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                var esMesa5 = body.Contains(QrMesa05);
                return JsonResp(HttpStatusCode.OK, new
                {
                    token = esMesa5 ? QrMesa05 : QrMesa08,
                    sucursalId = SucursalCentro, sede = "Sede Centro",
                    mesaId = esMesa5 ? Mesa05Id : Mesa08Id, salon = "Salón Principal",
                    numero = esMesa5 ? 5 : 8, venceUtc = reloj.GetUtcNow().AddHours(2),
                });
            }
            if (ruta == "/api/v1/public/mesa/sesion")
            {
                return JsonResp(HttpStatusCode.OK, new
                {
                    sesionMesaId = Guid.NewGuid(),
                    sesionComensalId = Guid.NewGuid(),
                    token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
                    venceUtc = reloj.GetUtcNow().AddHours(2),
                });
            }
            if (ruta == "/api/v1/public/carta/mesa")
                return JsonResp(HttpStatusCode.OK, CartaBasica());
            if (ruta == "/api/v1/public/pedidos" && req.Method == HttpMethod.Post)
            {
                postsEnServidor++;
                if (registradoAntesDeCaida)
                {
                    pedidosRegistradosEnMesa5++;
                }

                return JsonResp(HttpStatusCode.ServiceUnavailable, new { codigo = "central_no_disponible" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var mesaState = new MesaState(almacen, reloj, local);
        var mesasApi = new MesaServiceApi(Soporte.Cliente(api), reloj, () => mesaState.Contexto);
        var catalogoApi = new CatalogoServiceApi(Soporte.Cliente(api),
            s => mesaState.Contexto is { } c && c.SucursalId == s ? c.Token : null, reloj);
        var pedidosApi = new PedidoServiceApi(Soporte.Cliente(api));
        var carrito = new CarritoState(almacen);
        var reval = new RevalidacionCartaState(catalogoApi, carrito);
        var envio = new EnvioPedidoState(almacen, pedidosApi, carrito, mesaState, reval, reloj, local, mesasApi);

        // 1. En mesa 5 se envía un pedido cuyo resultado queda incierto (503).
        var m5 = (await mesasApi.ValidarAsync(QrMesa05)).Contexto!;
        carrito.AsignarMesa(m5.Clave, m5.SesionComensalId);
        await mesaState.EstablecerAsync(m5);
        await reval.RevalidarAsync(SucursalCentro);
        carrito.Agregar(reval.Carta!.Productos[0], 1);
        var rIncierto = await envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, rIncierto.Estado);
        Assert.Equal(1, postsEnServidor);

        // 2. El usuario cambia a mesa 8 (la sesión de mesa 5 sigue vigente).
        var m8 = (await mesasApi.ValidarAsync(QrMesa08)).Contexto!;
        carrito.AsignarMesa(m8.Clave, m8.SesionComensalId);
        await mesaState.EstablecerAsync(m8);
        Assert.Single(envio.PendientesDeOtrasAtenciones);

        // 3. Ni el reintento automático ni el manual disparan POST para mesa 5.
        var auto = await envio.ReintentarAsync(automatico: true, claveComensal: m5.ClaveComensal);
        var manual = await envio.ReintentarAsync(automatico: false, claveComensal: m5.ClaveComensal);
        Assert.Equal(EstadoConfirmacion.Bloqueado, auto.Estado);
        Assert.Equal(MotivoBloqueo.ContextoCambiado, auto.Motivo);
        Assert.Equal(EstadoConfirmacion.Bloqueado, manual.Estado);
        Assert.Equal(MotivoBloqueo.ContextoCambiado, manual.Motivo);
        Assert.Equal(1, postsEnServidor); // CERO POST nuevos!

        // 4. Ocultar el aviso (3.ª revisión: solo oculta el aviso genérico para el comensal actual) genera CERO POST
        //    y NO borra el envío pendiente de la mesa 5, que se conserva para su propio comensal.
        Assert.True(envio.MostrarAvisoGenericoEnviosPrevios);
        Assert.False(await envio.DescartarPendienteDeOtraAtencionAsync(m5.ClaveComensal)); // nunca descarta
        Assert.False(envio.MostrarAvisoGenericoEnviosPrevios); // aviso oculto solo para el comensal actual
        Assert.Single(envio.PendientesDeOtrasAtenciones); // el pendiente de mesa 5 se conserva
        Assert.NotNull(await almacen.LeerAsync(EnvioPedidoState.ClaveEnvioDe(m5)));
        Assert.Equal(1, postsEnServidor);
        Assert.Equal(registradoAntesDeCaida ? 1 : 0, pedidosRegistradosEnMesa5); // nunca se crea ni duplica!
    }

    [Fact]
    public async Task PedidoServiceApi_RechazaContextoDistintoDeSolicitud_ConCeroPost()
    {
        var posts = 0;
        var api = new ManejadorFalso(_ => { posts++; return new HttpResponseMessage(HttpStatusCode.Created); });
        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var ctxMesa8 = ContextoValido(Mesa08Id, 8);
        var solicitudMesa5 = new SolicitudPedido(
            SesionMesaId: Guid.NewGuid(), // distinta sesión de mesa!
            SesionComensalId: ctxMesa8.SesionComensalId!.Value,
            VersionCarta: 1, MedioPago: MediosPago.Caja, Comentario: null,
            Lineas: [new LineaSolicitudPedido(ProdLomo, 1, null)]);

        var r = await servicio.EnviarAsync(ctxMesa8, solicitudMesa5, Guid.NewGuid().ToString("D"));

        Assert.Equal(EstadoEnvio.NoAutorizado, r.Estado);
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task DispositivoCompartido_ComensalBNoVeNiPuedeDescartarNiReenviarPendienteDeComensalA()
    {
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var almacen = new SesionAlmacenMemoria();
        var local = new AlmacenLocalMemoria();
        var sesionMesaComun = Guid.NewGuid();
        var posts = 0;

        var api = new ManejadorFalso(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/public/carta/mesa")
                return JsonResp(HttpStatusCode.OK, CartaBasica());
            if (req.RequestUri!.AbsolutePath == "/api/v1/public/pedidos" && req.Method == HttpMethod.Post)
            {
                posts++;
                return JsonResp(HttpStatusCode.ServiceUnavailable, new { codigo = "central_no_disponible" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var ctxA = new ContextoMesa(QrMesa05, SucursalCentro, "Sede Centro", Mesa05Id, "Salón Principal", 5,
            reloj.GetUtcNow().AddHours(2), sesionMesaComun, default, Guid.NewGuid(),
            Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));
        var ctxB = new ContextoMesa(QrMesa05, SucursalCentro, "Sede Centro", Mesa05Id, "Salón Principal", 5,
            reloj.GetUtcNow().AddHours(2), sesionMesaComun, default, Guid.NewGuid(),
            Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));

        var mesaState = new MesaState(almacen, reloj, local);
        var catalogoApi = new CatalogoServiceApi(Soporte.Cliente(api), _ => QrMesa05, reloj);
        var pedidosApi = new PedidoServiceApi(Soporte.Cliente(api));
        var carrito = new CarritoState(almacen);
        var reval = new RevalidacionCartaState(catalogoApi, carrito);
        var envio = new EnvioPedidoState(almacen, pedidosApi, carrito, mesaState, reval, reloj, local);

        // Comensal A deja envío incierto en la mesa 5.
        carrito.AsignarMesa(ctxA.Clave, ctxA.SesionComensalId);
        await mesaState.EstablecerAsync(ctxA);
        await reval.RevalidarAsync(SucursalCentro);
        carrito.Agregar(reval.Carta!.Productos[0], 1);
        Assert.Equal(EstadoConfirmacion.Verificando, (await envio.ConfirmarAsync()).Estado);
        Assert.Equal(1, posts);

        // Comensal B usa el mismo dispositivo en la misma mesa y misma atención.
        carrito.AsignarMesa(ctxB.Clave, ctxB.SesionComensalId);
        await mesaState.EstablecerAsync(ctxB);

        Assert.Null(envio.Pendiente);
        Assert.Null(envio.AvisoTrasCierre);
        Assert.Empty(envio.PendientesDeOtrasAtenciones); // no ve referencias de A
        Assert.False(await envio.DescartarPendienteDeOtraAtencionAsync(ctxA.ClaveComensal)); // no puede borrar aviso de A
        var intentoReenvioB = await envio.ReintentarAsync(automatico: false, claveComensal: ctxA.ClaveComensal);
        Assert.Equal(EstadoConfirmacion.Bloqueado, intentoReenvioB.Estado);
        Assert.Equal(1, posts); // CERO POST adicionales!
    }

    // ==================== PUNTO 2: RESPUESTA 200/201 NO INTERPRETABLE ====================

    [Theory]
    [InlineData(HttpStatusCode.Created, "")]
    [InlineData(HttpStatusCode.OK, "{json-malformado")]
    [InlineData(HttpStatusCode.Created, """{"id":"00000000-0000-0000-0000-000000000000","numero":"QR-1","total":25.00}""")]
    public async Task Respuesta200O201NoInterpretable_ConservaCarritoClaveYRecuperaConUnaSolaAlta(
        HttpStatusCode statusInicial, string cuerpoInicial)
    {
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var almacen = new SesionAlmacenMemoria();
        var logger = new LoggerCaptura<PedidoServiceApi>();
        var pedidoId = Guid.NewGuid();
        var clavesRecibidas = new List<string>();
        var intento = 0;

        var api = new ManejadorFalso(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/public/carta/mesa")
                return JsonResp(HttpStatusCode.OK, CartaBasica());
            if (req.RequestUri!.AbsolutePath == "/api/v1/public/pedidos" && req.Method == HttpMethod.Post)
            {
                intento++;
                clavesRecibidas.Add(req.Headers.GetValues("Idempotency-Key").Single());
                if (intento == 1)
                {
                    return new HttpResponseMessage(statusInicial)
                    {
                        Content = new StringContent(cuerpoInicial, Encoding.UTF8, "application/json"),
                    };
                }

                // 2.º intento con la misma Idempotency-Key -> 200 OK con el pedido ya registrado.
                return JsonResp(HttpStatusCode.OK, PedidoJson(pedidoId, "QR-RECUP0000001", 25.00m, "Enviado", "PendienteEnCaja"));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var ctx = ContextoValido(Mesa05Id, 5);
        var mesa = new MesaState(almacen, reloj);
        await mesa.EstablecerAsync(ctx);
        var carrito = new CarritoState(almacen);
        carrito.AsignarMesa(ctx.Clave, ctx.SesionComensalId);
        var reval = new RevalidacionCartaState(new CatalogoServiceApi(Soporte.Cliente(api), _ => QrMesa05, reloj), carrito);
        await reval.RevalidarAsync(SucursalCentro);
        carrito.Agregar(reval.Carta!.Productos[0], 1);
        var envio = new EnvioPedidoState(almacen, new PedidoServiceApi(Soporte.Cliente(api), logger), carrito, mesa, reval, reloj);

        // 1.er intento: 200/201 no interpretable -> resultado incierto, conserva carrito y clave.
        var r1 = await envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, r1.Estado);
        Assert.Contains("Estamos verificando tu pedido", r1.Mensaje, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(envio.Pendiente);
        Assert.False(carrito.Vacio);
        var claveOriginal = envio.Pendiente!.ClaveIdempotencia;

        // Mientras esté incierto, no se puede generar una nueva operación.
        var bloqueado = await envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, bloqueado.Estado);
        Assert.Equal(1, intento);

        // Log registra incidencia sin credenciales.
        Assert.Contains(logger.Mensajes, m => m.Nivel == LogLevel.Warning && !m.Texto.Contains(ctx.TokenComensal!));

        // 2.º intento (recuperación con misma sesión y clave) -> una sola alta y carrito vacío.
        var r2 = await envio.ReintentarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, r2.Estado);
        Assert.Equal(pedidoId, r2.Pedido!.Id);
        Assert.Null(envio.Pendiente);
        Assert.True(carrito.Vacio);
        Assert.Equal([claveOriginal, claveOriginal], clavesRecibidas);
    }

    // ==================== PUNTO 3: TOTALES INCOMPLETOS EN MIS PEDIDOS ====================

    [Fact]
    public async Task ListarPropios_ArregloVacioEsValidoYCompleto()
    {
        var api = new ManejadorFalso(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[]", Encoding.UTF8, "application/json"),
        });
        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var ctx = ContextoValido(Mesa05Id, 5);

        var lista = await servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value);

        Assert.Empty(lista);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""[{"id":""")]
    public async Task ListarPropios_PrimeraPaginaInvalida_DevuelveEstadoIncompleto(string cuerpoInvalido)
    {
        var api = new ManejadorFalso(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(cuerpoInvalido, Encoding.UTF8, "application/json"),
        });
        var ctx = ContextoValido(Mesa05Id, 5);
        var almacen = new SesionAlmacenMemoria();
        var mesa = new MesaState(almacen);
        await mesa.EstablecerAsync(ctx);
        var carrito = new CarritoState(almacen);
        var envio = new EnvioPedidoState(almacen, new PedidoServiceApi(Soporte.Cliente(api)), carrito, mesa,
            new RevalidacionCartaState(new CatalogoServiceApi(Soporte.Cliente(api), _ => QrMesa05), carrito));

        var r = await envio.ListarAsync();

        Assert.Equal(EstadoConsulta.Incompleto, r.Estado);
        Assert.Empty(r.Pedidos);
    }

    [Theory]
    [InlineData(true)]  // elemento null en la última página
    [InlineData(false)] // elemento con id vacío en la última página
    public async Task ListarPropios_UltimaPaginaConRegistroCorrupto_NoDevuelveSubtotalComoCuentaCompleta(bool elementoNulo)
    {
        var pagina1 = Enumerable.Range(1, 50)
            .Select(i => PedidoJson(Guid.NewGuid(), $"QR-{i:D12}", 20m, "Aceptado", "PendienteEnCaja"))
            .ToList();

        var corrupto = elementoNulo
            ? (object?)null
            : new { id = Guid.Empty, numero = "QR-CORR", total = 15m, estado = "Aceptado", estadoPago = "PendienteEnCaja" };
        var pagina2 = new object?[]
        {
            PedidoJson(Guid.NewGuid(), "QR-000000000051", 20m, "Aceptado", "PendienteEnCaja"),
            corrupto,
        };

        var api = new ManejadorFalso(req => req.RequestUri!.Query.Contains("pagina=1")
            ? JsonResp(HttpStatusCode.OK, pagina1)
            : JsonResp(HttpStatusCode.OK, pagina2));

        var ctx = ContextoValido(Mesa05Id, 5);
        var almacen = new SesionAlmacenMemoria();
        var mesa = new MesaState(almacen);
        await mesa.EstablecerAsync(ctx);
        var carrito = new CarritoState(almacen);
        var envio = new EnvioPedidoState(almacen, new PedidoServiceApi(Soporte.Cliente(api)), carrito, mesa,
            new RevalidacionCartaState(new CatalogoServiceApi(Soporte.Cliente(api), _ => QrMesa05), carrito));

        var r = await envio.ListarAsync();

        Assert.Equal(EstadoConsulta.Incompleto, r.Estado);
        Assert.Empty(r.Pedidos);
    }

    // ==================== PUNTO 4: CICLO DE VIDA DE _listadosEnCurso ====================

    [Fact]
    public async Task ListarPropios_RespuestaSincronaInmediata_SegundaConsultaLeeEstadoNuevoDeCaja()
    {
        var id = Guid.NewGuid();
        var estadoActual = "Enviado";
        var llamadas = 0;

        // ManejadorFalso devuelve Task.FromResult (respuesta síncrona inmediata).
        var api = new ManejadorFalso(_ =>
        {
            llamadas++;
            return JsonResp(HttpStatusCode.OK, new[] { PedidoJson(id, "QR-SYNC0000001", 25m, estadoActual, "PendienteEnCaja") });
        });

        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var ctx = ContextoValido(Mesa05Id, 5);

        var primera = await servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value);
        Assert.Equal(EstadoPedido.Enviado, Assert.Single(primera).Estado);

        // Caja acepta el pedido.
        estadoActual = "Aceptado";

        var segunda = await servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value);
        Assert.Equal(EstadoPedido.Aceptado, Assert.Single(segunda).Estado);
        Assert.Equal(2, llamadas);
    }

    [Fact]
    public async Task ListarPropios_DosConsultasSimultaneas_CancelarLaPrimeraNoAbortaLaSegunda()
    {
        var tcs = new TaskCompletionSource();
        var llamadas = 0;
        var id = Guid.NewGuid();

        var api = new ManejadorFalsoAsync(async (_, _) =>
        {
            Interlocked.Increment(ref llamadas);
            await tcs.Task;
            return JsonResp(HttpStatusCode.OK, new[] { PedidoJson(id, "QR-CONC0000001", 25m, "Aceptado", "PendienteEnCaja") });
        });

        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var ctx = ContextoValido(Mesa05Id, 5);

        using var cts1 = new CancellationTokenSource();
        using var cts2 = new CancellationTokenSource();

        var primera = servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value, cts1.Token);
        var segunda = servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value, cts2.Token);

        // Cancelamos únicamente el primer solicitante.
        cts1.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => primera);

        // Liberamos el servidor: el segundo solicitante debe completarse normalmente con 1 sola llamada HTTP.
        tcs.SetResult();
        var resultado2 = await segunda;
        Assert.Equal(id, Assert.Single(resultado2).Id);
        Assert.Equal(1, llamadas);
    }

    [Fact]
    public async Task ListarPropios_LimpiaEntradaTrasErrorYTrasCancelacion()
    {
        var llamadas = 0;
        var responderError = true;
        var tcsCancel = new TaskCompletionSource();

        var api = new ManejadorFalsoAsync(async (_, _) =>
        {
            var n = Interlocked.Increment(ref llamadas);
            if (n == 1 && responderError)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (n == 2)
                await tcsCancel.Task;
            return JsonResp(HttpStatusCode.OK, new[] { PedidoJson(Guid.NewGuid(), $"QR-CLEAN00000{n}", 25m, "Aceptado", "PendienteEnCaja") });
        });

        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var ctx = ContextoValido(Mesa05Id, 5);

        // 1. Error 503 -> se limpia.
        await Assert.ThrowsAsync<HttpRequestException>(() => servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value));
        responderError = false;

        // 2. Único solicitante se cancela -> la consulta interna termina y limpia.
        using var cts = new CancellationTokenSource();
        var t2 = servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t2);
        tcsCancel.SetResult();
        await Task.Delay(50);

        // 3. Siguiente consulta vuelve al servidor normalmente.
        var t3 = await servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value);
        Assert.Single(t3);
        Assert.Equal(3, llamadas);
    }

    // ==================== SOPORTE ====================

    private static ContextoMesa ContextoValido(Guid mesaId, int numero) => new(
        numero == 5 ? QrMesa05 : QrMesa08, SucursalCentro, "Sede Centro", mesaId, "Salón Principal", numero,
        DateTimeOffset.UtcNow.AddHours(2), Guid.NewGuid(), default, Guid.NewGuid(),
        TokenComensal: Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));

    private static object CartaBasica() => new
    {
        sucursalId = SucursalCentro, version = 1L, moneda = "PEN", restauranteDisponible = true,
        categorias = new[] { new { id = CatPlatos, nombre = "Platos" } },
        productos = new[] { new { id = ProdLomo, categoriaId = CatPlatos, nombre = "Lomo saltado", descripcion = "Clásico", imagenUrl = (string?)null, precio = 25.00m, disponible = true, publicado = true } },
    };

    private static object PedidoJson(Guid id, string numero, decimal total, string estado, string estadoPago) => new
    {
        id, numero, sucursalId = SucursalCentro, sede = "Sede Centro", mesaNumero = 5,
        registradoUtc = DateTimeOffset.UtcNow, moneda = "PEN", total, medioPago = "caja",
        estado, estadoPago, motivoRechazo = (string?)null, comentario = (string?)null,
        lineas = new[] { new { productoId = ProdLomo, nombre = "Lomo saltado", cantidad = 1, precioUnitario = total, observacion = "", subtotal = total } },
    };

    private static HttpResponseMessage JsonResp(HttpStatusCode status, object payload) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload, JsonWeb), Encoding.UTF8, "application/json"),
    };

    private sealed class ManejadorFalsoAsync(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => responder(request, ct);
    }

    private sealed class LoggerCaptura<T> : ILogger<T>
    {
        public List<(LogLevel Nivel, string Texto)> Mensajes { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Mensajes.Add((logLevel, formatter(state, exception)));
    }
}
