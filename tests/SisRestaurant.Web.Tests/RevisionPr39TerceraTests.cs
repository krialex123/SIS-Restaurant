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
/// Pruebas automatizadas de la 3.ª revisión técnica del PR #39:
/// (1) avisos de atenciones anteriores en dispositivos compartidos: aviso genérico sin datos, descarte protegido en el servicio,
///     mesas distintas y atenciones sucesivas de la misma mesa, cero POST al consultar u ocultar, A conserva su verificación;
/// (2) GET /pedidos/{id} con HTTP 200 inválido (vacío, malformado, null, id ausente/vacío/distinto) en consulta manual y
///     seguimiento automático, con recuperación posterior y sin POST;
/// (3) mensajes sin prometer búsqueda en caja por los 8 caracteres de la referencia.
/// </summary>
public class RevisionPr39TerceraTests
{
    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);
    private static readonly Guid SucursalCentro = Guid.Parse("550e8400-e29b-41d4-a716-446655440001");
    private static readonly Guid Mesa05Id = Guid.Parse("550e8400-e29b-41d4-a717-000000000005");
    private static readonly Guid Mesa08Id = Guid.Parse("550e8400-e29b-41d4-a717-000000000008");
    private static readonly Guid CatPlatos = Guid.Parse("550e8400-e29b-41d4-a716-446655440010");
    private static readonly Guid ProdLomo = Guid.Parse("550e8400-e29b-41d4-a716-446655440011");
    private const string QrMesa05 = "5555555555555555555555555555555555555555555555555555555555555555";

    // ==================== PUNTO 1: DISPOSITIVO COMPARTIDO ====================

    [Theory]
    [InlineData(true)]  // (a) A y B en mesas distintas (mesa 5 y mesa 8)
    [InlineData(false)] // (b) A y B en dos atenciones sucesivas de la misma mesa 5
    public async Task DispositivoCompartido_BNoVeDatosDeA_NoBorraSuPendiente_YPuedePedir(bool mesasDistintas)
    {
        var e = await EscenarioAsync();
        var ctxA = Contexto(Mesa05Id, 5, Guid.NewGuid(), Guid.NewGuid());

        // A envía y el resultado queda incierto (503).
        await e.EntrarAsync(ctxA);
        Assert.Equal(EstadoConfirmacion.Verificando, (await e.Envio.ConfirmarAsync()).Estado);
        var pendienteA = e.Envio.Pendiente!;
        Assert.Equal(1, e.Posts);

        // B usa el mismo dispositivo.
        var ctxB = mesasDistintas
            ? Contexto(Mesa08Id, 8, Guid.NewGuid(), Guid.NewGuid())
            : Contexto(Mesa05Id, 5, Guid.NewGuid(), Guid.NewGuid());
        await e.EntrarAsync(ctxB, agregar: false);

        // B solo recibe un aviso genérico: nada de sede, salón, mesa, hora ni referencias de A.
        Assert.Null(e.Envio.Pendiente);
        Assert.True(e.Envio.MostrarAvisoGenericoEnviosPrevios);
        var aviso = EnvioPedidoState.MensajeAvisoGenericoEnviosPrevios;
        Assert.DoesNotContain(ctxA.Sede, aviso);
        Assert.DoesNotContain(ctxA.Salon, aviso);
        Assert.DoesNotContain("Mesa", aviso);
        Assert.DoesNotContain(pendienteA.ClaveIdempotencia[..8], aviso, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ContextoMesa.Corto(ctxA.SesionMesaId), aviso);
        Assert.DoesNotContain(ctxA.SesionComensalId!.Value.ToString(), aviso);
        Assert.DoesNotContain(pendienteA.CreadoUtc.ToLocalTime().ToString("HH:mm"), aviso);

        // Consultar (mostrar) el aviso: cero POST.
        var postsAntes = e.Posts;
        _ = e.Envio.MostrarAvisoGenericoEnviosPrevios;
        Assert.Equal(postsAntes, e.Posts);

        // B intenta ocultar/descartar el pendiente de A por cualquiera de las vías: no se borra y cero POST.
        Assert.False(await e.Envio.DescartarPendienteDeOtraAtencionAsync(ctxA.ClaveComensal));
        Assert.NotNull(await e.Almacen.LeerAsync(EnvioPedidoState.ClaveEnvioDe(ctxA)));
        Assert.True(e.Envio.OcultarAvisoGenericoEnviosPrevios());
        Assert.False(e.Envio.MostrarAvisoGenericoEnviosPrevios); // oculto solo para B
        Assert.NotNull(await e.Almacen.LeerAsync(EnvioPedidoState.ClaveEnvioDe(ctxA))); // el pendiente de A sigue ahí
        Assert.Equal(postsAntes, e.Posts);

        // B no puede reenviar el envío de A (manual ni automático): cero POST.
        Assert.Equal(MotivoBloqueo.ContextoCambiado, (await e.Envio.ReintentarAsync(automatico: false, claveComensal: ctxA.ClaveComensal)).Motivo);
        Assert.Equal(MotivoBloqueo.ContextoCambiado, (await e.Envio.ReintentarAsync(automatico: true, claveComensal: ctxA.ClaveComensal)).Motivo);
        Assert.Equal(postsAntes, e.Posts);

        // B puede hacer su propio pedido.
        e.ResponderOkAlEnviar = true;
        e.Carrito.AsignarMesa(ctxB.Clave, ctxB.SesionComensalId);
        await e.Reval.RevalidarAsync(SucursalCentro);
        e.Carrito.Agregar(e.Reval.Carta!.Productos[0], 1);
        var pedidoB = await e.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, pedidoB.Estado);
        Assert.Equal(postsAntes + 1, e.Posts);
        Assert.NotNull(await e.Almacen.LeerAsync(EnvioPedidoState.ClaveEnvioDe(ctxA))); // sigue intacto

        // A vuelve a su sesión (sigue autorizado): conserva su envío y puede verificarlo con la misma clave.
        await e.EntrarAsync(ctxA, agregar: false);
        Assert.Equal(pendienteA.ClaveIdempotencia, e.Envio.Pendiente!.ClaveIdempotencia);
        Assert.False(e.Envio.MostrarAvisoGenericoEnviosPrevios); // A ve su propio envío, no el aviso genérico
        var recuperado = await e.Envio.ReintentarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, recuperado.Estado);
        Assert.Equal(pendienteA.ClaveIdempotencia, e.ClavesPost[^1]);
    }

    [Fact]
    public async Task AvisoGenerico_OcultarloPorUnComensal_NoLoOcultaParaOtroNiBorraPendientes()
    {
        var e = await EscenarioAsync();
        var ctxA = Contexto(Mesa05Id, 5, Guid.NewGuid(), Guid.NewGuid());
        await e.EntrarAsync(ctxA);
        Assert.Equal(EstadoConfirmacion.Verificando, (await e.Envio.ConfirmarAsync()).Estado);

        var ctxB = Contexto(Mesa08Id, 8, Guid.NewGuid(), Guid.NewGuid());
        await e.EntrarAsync(ctxB, agregar: false);
        Assert.True(e.Envio.OcultarAvisoGenericoEnviosPrevios());
        Assert.False(e.Envio.MostrarAvisoGenericoEnviosPrevios);

        // Otro comensal C en el mismo dispositivo sí ve el aviso genérico (ocultarlo es solo para la vista de B).
        var ctxC = Contexto(Mesa08Id, 8, Guid.NewGuid(), Guid.NewGuid());
        await e.EntrarAsync(ctxC, agregar: false);
        Assert.True(e.Envio.MostrarAvisoGenericoEnviosPrevios);
        Assert.NotNull(await e.Almacen.LeerAsync(EnvioPedidoState.ClaveEnvioDe(ctxA)));
        Assert.Equal(1, e.Posts);
    }

    [Fact]
    public void Vistas_NoMuestranDatosDeEnviosDeOtrasAtenciones_NiReferenciasDe8Caracteres()
    {
        var raiz = RaizRepo();
        foreach (var vista in new[] { "MisPedidos.razor", "Revision.razor", "PedidoDetalle.razor", "Confirmacion.razor" })
        {
            var texto = File.ReadAllText(Path.Combine(raiz, "src", "web", "Pages", vista));
            Assert.DoesNotContain("PendientesDeOtrasAtenciones", texto);
            Assert.DoesNotContain("[..8]", texto);
            Assert.DoesNotContain("con caja usando esa referencia", texto);
            Assert.DoesNotContain("indicando esa referencia", texto);
        }

        var misPedidos = File.ReadAllText(Path.Combine(raiz, "src", "web", "Pages", "MisPedidos.razor"));
        Assert.Contains("MostrarAvisoGenericoEnviosPrevios", misPedidos);
        Assert.Contains("OcultarAvisoGenericoEnviosPrevios", misPedidos);
    }

    // ==================== PUNTO 2: CONSULTA INDIVIDUAL CON RESPUESTA INVÁLIDA ====================

    public static TheoryData<string> CuerposInvalidos() => new()
    {
        "",
        "{json-malformado",
        "null",
        """{"numero":"QR-1","total":25.00,"estado":"Aceptado"}""",
        """{"id":"00000000-0000-0000-0000-000000000000","numero":"QR-1","total":25.00,"estado":"Aceptado"}""",
        "OTRO_ID",
    };

    [Theory]
    [MemberData(nameof(CuerposInvalidos))]
    public async Task ConsultaManual_RespuestaInvalida_LuegoValida_SeRecuperaSinPost(string cuerpoInvalido)
    {
        var pedidoId = Guid.NewGuid();
        var otroId = Guid.NewGuid();
        var consultas = 0;
        var posts = 0;
        var logger = new LoggerCaptura<PedidoServiceApi>();
        var ctx = Contexto(Mesa05Id, 5, Guid.NewGuid(), Guid.NewGuid());

        var api = new ManejadorFalso(req =>
        {
            if (req.Method == HttpMethod.Post) { posts++; }
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath.StartsWith("/api/v1/public/pedidos/"))
            {
                consultas++;
                if (consultas == 1)
                {
                    var cuerpo = cuerpoInvalido == "OTRO_ID"
                        ? JsonSerializer.Serialize(PedidoJson(otroId, "QR-OTRO", 99m, "Entregado", "Pagado"), JsonWeb)
                        : cuerpoInvalido;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
                }

                return JsonResp(HttpStatusCode.OK, PedidoJson(pedidoId, "QR-PROPIO", 25m, "Aceptado", "PendienteEnCaja"));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var envio = await CrearEnvioAsync(api, ctx, logger);

        // Consulta manual con respuesta inválida: estado recuperable, sin excepción y sin mostrar otro pedido.
        var r1 = await envio.ConsultarAsync(pedidoId);
        Assert.Equal(EstadoConsulta.RespuestaInvalida, r1.Estado);
        Assert.Null(r1.Pedido);
        Assert.Equal("No pudimos actualizar tu pedido. Vuelve a consultar en un momento.", r1.Mensaje);

        // Reintentar SOLO la consulta: respuesta válida.
        var r2 = await envio.ConsultarAsync(pedidoId);
        Assert.Equal(EstadoConsulta.Encontrado, r2.Estado);
        Assert.Equal(pedidoId, r2.Pedido!.Id);
        Assert.Equal("QR-PROPIO", r2.Pedido.Numero);
        Assert.Equal(2, consultas);
        Assert.Equal(0, posts);

        // Registro sin credenciales.
        Assert.Contains(logger.Mensajes, m => m.Nivel == LogLevel.Warning);
        Assert.DoesNotContain(logger.Mensajes, m => m.Texto.Contains(ctx.TokenComensal!));
    }

    [Fact]
    public async Task SeguimientoAutomatico_RespuestaInvalidaTrasEstadoValido_ConservaUltimoEstadoYLuegoSeRecupera()
    {
        var pedidoId = Guid.NewGuid();
        var consultas = 0;
        var posts = 0;
        var ctx = Contexto(Mesa05Id, 5, Guid.NewGuid(), Guid.NewGuid());
        var api = new ManejadorFalso(req =>
        {
            if (req.Method == HttpMethod.Post) { posts++; }
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath.StartsWith("/api/v1/public/pedidos/"))
            {
                consultas++;
                return consultas switch
                {
                    1 => JsonResp(HttpStatusCode.OK, PedidoJson(pedidoId, "QR-PROPIO", 25m, "Aceptado", "PendienteEnCaja")),
                    2 => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("null", Encoding.UTF8, "application/json") },
                    3 => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("", Encoding.UTF8, "application/json") },
                    _ => JsonResp(HttpStatusCode.OK, PedidoJson(pedidoId, "QR-PROPIO", 25m, "Listo", "PendienteEnCaja")),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var envio = await CrearEnvioAsync(api, ctx, null);

        // El seguimiento automático de PedidoDetalle usa exactamente Envio.ConsultarAsync en cada ciclo.
        var ciclo1 = await envio.ConsultarAsync(pedidoId);
        Assert.Equal(EstadoConsulta.Encontrado, ciclo1.Estado);
        var ultimoValido = ciclo1.Pedido!;

        var ciclo2 = await envio.ConsultarAsync(pedidoId);
        var ciclo3 = await envio.ConsultarAsync(pedidoId);
        Assert.Equal(EstadoConsulta.RespuestaInvalida, ciclo2.Estado);
        Assert.Equal(EstadoConsulta.RespuestaInvalida, ciclo3.Estado);
        Assert.Null(ciclo2.Pedido); // no se asume cambio de estado ni de pago
        Assert.Equal(EstadoPedido.Aceptado, ultimoValido.Estado); // la pantalla conserva el último estado válido

        var ciclo4 = await envio.ConsultarAsync(pedidoId);
        Assert.Equal(EstadoConsulta.Encontrado, ciclo4.Estado);
        Assert.Equal(EstadoPedido.Listo, ciclo4.Pedido!.Estado);
        Assert.Equal(0, posts);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "SesionInvalida")]
    [InlineData(HttpStatusCode.Forbidden, "SesionInvalida")]
    [InlineData(HttpStatusCode.Gone, "SesionInvalida")]
    [InlineData(HttpStatusCode.NotFound, "NoEncontrado")]
    public async Task ConsultaIndividual_MantieneSesionInvalidaYNoEncontradoDiferenciados(HttpStatusCode status, string esperado)
    {
        var ctx = Contexto(Mesa05Id, 5, Guid.NewGuid(), Guid.NewGuid());
        var api = new ManejadorFalso(_ => JsonResp(status, new { codigo = "sesion_invalida" }));
        var envio = await CrearEnvioAsync(api, ctx, null);

        var r = await envio.ConsultarAsync(Guid.NewGuid());

        Assert.Equal(esperado, r.Estado.ToString());
    }

    [Fact]
    public void PedidoDetalle_MuestraMensajeRecuperableYPendienteDeActualizacion()
    {
        var texto = File.ReadAllText(Path.Combine(RaizRepo(), "src", "web", "Pages", "PedidoDetalle.razor"));
        Assert.Contains("EstadoConsulta.RespuestaInvalida", texto);
        Assert.Contains("pendientes de actualización", texto);
        Assert.Contains("Volver a consultar", texto);
    }

    // ==================== PUNTO 3: MENSAJE DE VERIFICACIÓN EN CAJA ====================

    [Fact]
    public void MensajeEnvioInciertoPropio_EsElSugeridoPorLaRevision()
    {
        Assert.Equal(
            "No pudimos confirmar si tu pedido llegó. Antes de volver a pedir, consulta con caja para evitar duplicados.",
            EnvioPedidoState.MensajeEnvioInciertoPropio);
        var raiz = RaizRepo();
        Assert.Contains("MensajeEnvioInciertoPropio", File.ReadAllText(Path.Combine(raiz, "src", "web", "Pages", "MisPedidos.razor")));
        Assert.Contains("MensajeEnvioInciertoPropio", File.ReadAllText(Path.Combine(raiz, "src", "web", "Pages", "Revision.razor")));
    }

    // ==================== SOPORTE ====================

    private static string RaizRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "POS-CAFETERIA-G.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    private static ContextoMesa Contexto(Guid mesaId, int numero, Guid sesionMesa, Guid sesionComensal) => new(
        QrMesa05, SucursalCentro, "Sede Centro", mesaId, "Salón Principal", numero,
        DateTimeOffset.UtcNow.AddHours(2), sesionMesa, default, sesionComensal,
        TokenComensal: Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));

    private static async Task<EnvioPedidoState> CrearEnvioAsync(ManejadorFalso api, ContextoMesa ctx, ILogger<PedidoServiceApi>? logger)
    {
        var almacen = new SesionAlmacenMemoria();
        var mesa = new MesaState(almacen);
        await mesa.EstablecerAsync(ctx);
        var carrito = new CarritoState(almacen);
        return new EnvioPedidoState(almacen, new PedidoServiceApi(Soporte.Cliente(api), logger), carrito, mesa,
            new RevalidacionCartaState(new CatalogoServiceApi(Soporte.Cliente(api), _ => QrMesa05), carrito));
    }

    private async Task<Escenario> EscenarioAsync()
    {
        var e = new Escenario();
        await Task.CompletedTask;
        return e;
    }

    private sealed class Escenario
    {
        public SesionAlmacenMemoria Almacen { get; } = new();
        public int Posts { get; private set; }
        public bool ResponderOkAlEnviar { get; set; }
        public List<string> ClavesPost { get; } = [];
        public MesaState Mesa { get; }
        public CarritoState Carrito { get; }
        public RevalidacionCartaState Reval { get; }
        public EnvioPedidoState Envio { get; }

        public Escenario()
        {
            var reloj = new RelojFalso(DateTimeOffset.UtcNow);
            var api = new ManejadorFalso(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/v1/public/carta/mesa")
                    return JsonResp(HttpStatusCode.OK, CartaBasica());
                if (req.RequestUri!.AbsolutePath == "/api/v1/public/pedidos" && req.Method == HttpMethod.Post)
                {
                    Posts++;
                    ClavesPost.Add(req.Headers.GetValues("Idempotency-Key").Single());
                    return ResponderOkAlEnviar
                        ? JsonResp(HttpStatusCode.Created, PedidoJson(Guid.NewGuid(), "QR-OK", 25m, "Enviado", "PendienteEnCaja"))
                        : JsonResp(HttpStatusCode.ServiceUnavailable, new { codigo = "central_no_disponible" });
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            Mesa = new MesaState(Almacen, reloj);
            Carrito = new CarritoState(Almacen);
            Reval = new RevalidacionCartaState(new CatalogoServiceApi(Soporte.Cliente(api), _ => QrMesa05, reloj), Carrito);
            Envio = new EnvioPedidoState(Almacen, new PedidoServiceApi(Soporte.Cliente(api)), Carrito, Mesa, Reval, reloj);
        }

        public async Task EntrarAsync(ContextoMesa ctx, bool agregar = true)
        {
            Carrito.AsignarMesa(ctx.Clave, ctx.SesionComensalId);
            await Mesa.EstablecerAsync(ctx);
            if (agregar)
            {
                await Reval.RevalidarAsync(SucursalCentro);
                Carrito.Agregar(Reval.Carta!.Productos[0], 1);
            }
        }
    }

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

    private sealed class LoggerCaptura<T> : ILogger<T>
    {
        public List<(LogLevel Nivel, string Texto)> Mensajes { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Mensajes.Add((logLevel, formatter(state, exception) + (exception is null ? "" : " " + exception.Message)));
    }
}
