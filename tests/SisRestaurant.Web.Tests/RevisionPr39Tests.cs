using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>
/// Pruebas automatizadas de la 1ra revisión técnica del PR #39:
/// (1) Invalidación anticipada y recuperación de sesiones + diferenciación de 4 motivos + protección de envíos inciertos;
/// (2) Paginación completa (>50 pedidos), deduplicación, coalescing concurrente e interrupción en página intermedia;
/// (3) Estados desconocidos, vacíos y respuestas incompletas, exclusión de totales y registro sanitizado sin credenciales.
/// </summary>
public class RevisionPr39Tests
{
    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);
    private static readonly Guid SucursalCentro = Guid.Parse("550e8400-e29b-41d4-a716-446655440001");
    private static readonly Guid MesaCentro01 = Guid.Parse("550e8400-e29b-41d4-a717-000000000001");
    private static readonly Guid CatPlatos = Guid.Parse("550e8400-e29b-41d4-a716-446655440010");
    private static readonly Guid ProdLomo = Guid.Parse("550e8400-e29b-41d4-a716-446655440011");
    private const string QrCentro = "1111111111111111111111111111111111111111111111111111111111111111";

    // ==================== 1. INVALIDACIÓN Y RECUPERACIÓN DE SESIONES ====================

    [Fact]
    public async Task ReabrirCarta_EnviaIdentificadorAnteriorSinGuardarBearerEnLocal()
    {
        var local = new AlmacenLocalMemoria();
        var id = Guid.NewGuid();
        var mesa = Guid.NewGuid();
        var secreto = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var vence = DateTimeOffset.UtcNow.AddHours(1);
        var inicial = new MesaState(new SesionAlmacenMemoria(), TimeProvider.System, local);
        await inicial.EstablecerAsync(new ContextoMesa(QrCentro, SucursalCentro, "Centro",
            MesaCentro01, "Principal", 1, vence, mesa, Guid.Empty, id, secreto));
        var nueva = new MesaState(new SesionAlmacenMemoria(), TimeProvider.System, local);
        await nueva.InicializarAsync();
        Assert.Null(nueva.Contexto);
        var api = new ManejadorFalsoAsync(async (req, ct) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/validar", StringComparison.Ordinal))
                return JsonResp(HttpStatusCode.OK, new { token = QrCentro, sucursalId = SucursalCentro,
                    sede = "Centro", mesaId = MesaCentro01, salon = "Principal", numero = 1, venceUtc = vence });
            var cuerpo = await req.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain(secreto, cuerpo);
            using var json = JsonDocument.Parse(cuerpo);
            Assert.Equal(id, json.RootElement.GetProperty("comensalAnterior").GetGuid());
            return JsonResp(HttpStatusCode.OK, new { sesionMesaId = mesa, sesionComensalId = id,
                token = secreto, venceUtc = vence });
        });
        var servicio = new MesaServiceApi(Soporte.Cliente(api));
        var resultado = await servicio.ValidarAsync(QrCentro, nueva.IdentidadPara(QrCentro));
        Assert.Equal(id, resultado.Contexto!.SesionComensalId);
    }

    [Fact]
    public async Task SesionInvalidadaAntesDeVenceUtc_LimpiaMemoriaYStorage_YNoReutilizaTokenRechazado()
    {
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var almacen = new SesionAlmacenMemoria();
        var local = new AlmacenLocalMemoria();
        var sesionesEmitidas = 0;
        var autorizar = true;

        var api = new ManejadorFalsoAsync(async (req, ct) =>
        {
            var ruta = req.RequestUri!.AbsolutePath;
            if (ruta == "/api/v1/public/mesa/validar")
            {
                return JsonResp(HttpStatusCode.OK, new
                {
                    token = QrCentro, sucursalId = SucursalCentro, sede = "Sede Centro",
                    mesaId = MesaCentro01, salon = "Salón Principal", numero = 1,
                    venceUtc = reloj.GetUtcNow().AddHours(2),
                });
            }

            if (ruta == "/api/v1/public/mesa/sesion")
            {
                sesionesEmitidas++;
                return JsonResp(HttpStatusCode.OK, new
                {
                    sesionMesaId = Guid.NewGuid(),
                    sesionComensalId = Guid.NewGuid(),
                    token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
                    venceUtc = reloj.GetUtcNow().AddHours(2),
                });
            }

            if (ruta == "/api/v1/public/carta/mesa")
            {
                return JsonResp(HttpStatusCode.OK, CartaBasica());
            }

            if (ruta == "/api/v1/public/pedidos" && req.Method == HttpMethod.Get)
            {
                if (!autorizar)
                    return JsonResp(HttpStatusCode.Unauthorized, new { codigo = "sesion_vencida" });
                return JsonResp(HttpStatusCode.OK, Array.Empty<object>());
            }

            await Task.CompletedTask;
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

        // 1. Escaneo inicial (sesión válida por 2 horas localmente).
        var inicial = (await mesasApi.ValidarAsync(QrCentro)).Contexto!;
        await mesaState.EstablecerAsync(inicial);
        Assert.Equal(1, sesionesEmitidas);
        Assert.NotNull(await almacen.LeerAsync(MesaState.Clave));

        // 2. El servidor invalida la sesión ANTES de VenceUtc (solo pasaron 5 minutos).
        reloj.Avanzar(TimeSpan.FromMinutes(5));
        autorizar = false;
        var lista = await envio.ListarAsync();

        Assert.Equal(EstadoConsulta.SesionInvalida, lista.Estado);
        Assert.Equal(EstadoSesionMesa.Vencida, lista.Sesion);
        Assert.Null(mesaState.Contexto); // memoria limpia
        Assert.Null(await almacen.LeerAsync(MesaState.Clave)); // sessionStorage limpio
        Assert.Null(mesaState.IdentidadPara(QrCentro)); // identidad invalidada removida
        Assert.Equal(EstadoSesionMesa.Vencida, await mesasApi.VerificarSesionAsync(inicial, inicial.SesionComensalId!.Value));

        // 3. Una consulta posterior no golpea al servidor y mantiene el estado de sesión inválida.
        var llamadasAntes = api.TotalPeticiones;
        var segundaConsulta = await envio.ConsultarAsync(Guid.NewGuid());
        Assert.Equal(EstadoConsulta.SesionInvalida, segundaConsulta.Estado);
        Assert.Equal(llamadasAntes, api.TotalPeticiones);

        // 4. Al reescanear el QR válido, NO reutiliza el token rechazado y pide una nueva sesión al servidor.
        autorizar = true;
        var nueva = (await mesasApi.ValidarAsync(QrCentro, inicial.Identidad)).Contexto!;
        Assert.Equal(2, sesionesEmitidas);
        Assert.NotEqual(inicial.TokenComensal, nueva.TokenComensal);
        Assert.NotEqual(inicial.SesionComensalId, nueva.SesionComensalId);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "sesion_vencida", EstadoSesionMesa.Vencida, "venció")]
    [InlineData(HttpStatusCode.Unauthorized, "atencion_cerrada", EstadoSesionMesa.AtencionCerrada, "cerró")]
    [InlineData(HttpStatusCode.Gone, "qr_revocado", EstadoSesionMesa.QrRevocado, "ya no está activo")]
    [InlineData(HttpStatusCode.Forbidden, "mesa_no_habilitada", EstadoSesionMesa.MesaNoHabilitada, "temporalmente bloqueada")]
    [InlineData(HttpStatusCode.Forbidden, "mesa_bloqueada", EstadoSesionMesa.MesaNoHabilitada, "temporalmente bloqueada")]
    public async Task DiferenciaLosCuatroMotivosDeInvalidacionDeSesion(
        HttpStatusCode status, string codigo, EstadoSesionMesa esperado, string textoEsperado)
    {
        var api = new ManejadorFalso(_ => JsonResp(status, new { codigo }));
        var pedidosApi = new PedidoServiceApi(Soporte.Cliente(api));
        var ctx = ContextoValido();

        var ex = await Assert.ThrowsAsync<SesionPedidoInvalidaException>(() =>
            pedidosApi.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value));

        Assert.Equal(esperado, ex.Estado);
        Assert.Contains(textoEsperado, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EnvioInciertoPrevioAInvalidacion_NoSeReenviaAutomaticamenteEnNuevaAtencion()
    {
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var almacen = new SesionAlmacenMemoria();
        var local = new AlmacenLocalMemoria();
        var responder503 = true;
        var autorizarListar = true;
        var postsPedidos = 0;

        var api = new ManejadorFalso(req =>
        {
            var ruta = req.RequestUri!.AbsolutePath;
            if (ruta == "/api/v1/public/mesa/validar")
                return JsonResp(HttpStatusCode.OK, new { token = QrCentro, sucursalId = SucursalCentro, sede = "Sede Centro", mesaId = MesaCentro01, salon = "Salón Principal", numero = 1, venceUtc = reloj.GetUtcNow().AddHours(2) });
            if (ruta == "/api/v1/public/mesa/sesion")
                return JsonResp(HttpStatusCode.OK, new { sesionMesaId = Guid.NewGuid(), sesionComensalId = Guid.NewGuid(), token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)), venceUtc = reloj.GetUtcNow().AddHours(2) });
            if (ruta == "/api/v1/public/carta/mesa")
                return JsonResp(HttpStatusCode.OK, CartaBasica());
            if (ruta == "/api/v1/public/pedidos" && req.Method == HttpMethod.Post)
            {
                postsPedidos++;
                if (responder503) return JsonResp(HttpStatusCode.ServiceUnavailable, new { codigo = "central_no_disponible" });
                return JsonResp(HttpStatusCode.Created, PedidoJson(Guid.NewGuid(), "QR-NUEVO0000001", 25m, "Enviado", "PendienteEnCaja"));
            }
            if (ruta == "/api/v1/public/pedidos" && req.Method == HttpMethod.Get)
                return autorizarListar ? JsonResp(HttpStatusCode.OK, Array.Empty<object>()) : JsonResp(HttpStatusCode.Unauthorized, new { codigo = "atencion_cerrada" });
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

        // 1. Sesión 1 genera envío incierto (503).
        var s1 = (await mesasApi.ValidarAsync(QrCentro)).Contexto!;
        carrito.AsignarMesa(s1.Clave, s1.SesionComensalId);
        await mesaState.EstablecerAsync(s1);
        await reval.RevalidarAsync(SucursalCentro);
        carrito.Agregar(reval.Carta!.Productos[0], 1);
        var rIncierto = await envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, rIncierto.Estado);
        Assert.Equal(1, postsPedidos);

        // 2. La atención se cierra (401 atencion_cerrada) y se invalida la sesión.
        autorizarListar = false;
        var rLista = await envio.ListarAsync();
        Assert.Equal(EstadoConsulta.SesionInvalida, rLista.Estado);
        Assert.Equal(EstadoSesionMesa.AtencionCerrada, rLista.Sesion);

        // 3. Reescaneo crea nueva atención (s2). El carrito se reinicia, el envío incierto de s1 NO es Pendiente ni se reenvía solo.
        responder503 = false;
        autorizarListar = true;
        var s2 = (await mesasApi.ValidarAsync(QrCentro)).Contexto!;
        Assert.True(carrito.AsignarMesa(s2.Clave, s2.SesionComensalId));
        await mesaState.EstablecerAsync(s2);
        await envio.LimpiarHistorialDeOtrasAtencionesAsync(s2);

        Assert.Null(envio.Pendiente);
        Assert.Single(envio.PendientesDeOtrasAtenciones);
        var intentoAuto = await envio.ReintentarAsync(automatico: true);
        Assert.Equal(EstadoConfirmacion.Bloqueado, intentoAuto.Estado);
        Assert.Equal(1, postsPedidos); // ningún reenvío automático indebido
    }

    // ==================== 2. PAGINACIÓN Y CONSISTENCIA DE IMPORTES ====================

    [Fact]
    public async Task PaginacionCompleta_125PedidosEnTresPaginasConDuplicadosYEstadosDePago_CalculaTotalesExactos()
    {
        var todos = new List<object>();
        decimal esperadoPendiente = 0m;
        decimal esperadoPagado = 0m;

        for (var i = 1; i <= 125; i++)
        {
            var id = Guid.NewGuid();
            var total = 10.00m + (i % 5);
            string estado;
            string estadoPago;
            if (i % 10 == 0)
            {
                estado = "Rechazado";
                estadoPago = "PendienteEnCaja";
            }
            else if (i % 3 == 0)
            {
                estado = "Entregado";
                estadoPago = "Pagado";
                esperadoPagado += total;
            }
            else
            {
                estado = "Aceptado";
                estadoPago = "PendienteEnCaja";
                esperadoPendiente += total;
            }

            todos.Add(PedidoJson(id, $"QR-{i:D12}", total, estado, estadoPago));
        }

        // Simulamos un registro duplicado en el borde entre página 1 y página 2 (desplazamiento por inserción concurrente).
        var paginasConsultadas = new List<int>();
        var api = new ManejadorFalso(req =>
        {
            var query = req.RequestUri!.Query;
            var pagina = int.Parse(query.Split("pagina=")[1].Split('&')[0]);
            paginasConsultadas.Add(pagina);
            var slice = pagina switch
            {
                1 => todos.Take(50).ToList(),
                2 => todos.Skip(49).Take(50).ToList(), // repite el elemento 50!
                3 => todos.Skip(99).Take(50).ToList(), // últimos 26 elementos (<50 -> fin)
                _ => [],
            };
            return JsonResp(HttpStatusCode.OK, slice);
        });

        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var ctx = ContextoValido();
        var lista = await servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value);

        Assert.Equal([1, 2, 3], paginasConsultadas);
        Assert.Equal(125, lista.Count); // sin duplicados
        Assert.Equal(esperadoPendiente, lista.Where(p => p.PendienteDePago).Sum(p => p.Total));
        Assert.Equal(esperadoPagado, lista.Where(p => p.ConfirmadoPagado).Sum(p => p.Total));
    }

    [Fact]
    public async Task PaginacionConcurrente_CoalesceEnUnaSolaSecuenciaHttp()
    {
        var tcs = new TaskCompletionSource();
        var llamadas = 0;
        var api = new ManejadorFalsoAsync(async (_, _) =>
        {
            Interlocked.Increment(ref llamadas);
            await tcs.Task;
            return JsonResp(HttpStatusCode.OK, new[] { PedidoJson(Guid.NewGuid(), "QR-000000000001", 25m, "Aceptado", "PendienteEnCaja") });
        });

        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var ctx = ContextoValido();

        var tareas = Enumerable.Range(0, 4)
            .Select(_ => servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value))
            .ToArray();
        tcs.SetResult();
        var resultados = await Task.WhenAll(tareas);

        Assert.Equal(1, llamadas);
        Assert.All(resultados, r => Assert.Single(r));
    }

    [Fact]
    public async Task InterrupcionEnPaginaDos_DevuelveEstadoIncompletoYNoPresentaTotalesParciales()
    {
        var pagina1 = Enumerable.Range(1, 50)
            .Select(i => PedidoJson(Guid.NewGuid(), $"QR-{i:D12}", 20m, "Aceptado", "PendienteEnCaja"))
            .ToList();

        var api = new ManejadorFalso(req =>
        {
            if (req.RequestUri!.Query.Contains("pagina=1"))
                return JsonResp(HttpStatusCode.OK, pagina1);
            return JsonResp(HttpStatusCode.ServiceUnavailable, new { codigo = "central_no_disponible" });
        });

        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var almacen = new SesionAlmacenMemoria();
        var mesa = new MesaState(almacen, reloj);
        await mesa.EstablecerAsync(ContextoValido());
        var pedidosApi = new PedidoServiceApi(Soporte.Cliente(api));
        var carrito = new CarritoState(almacen);
        var reval = new RevalidacionCartaState(new CatalogoServiceApi(Soporte.Cliente(api), _ => QrCentro, reloj), carrito);
        var envio = new EnvioPedidoState(almacen, pedidosApi, carrito, mesa, reval, reloj);

        var r = await envio.ListarAsync();

        Assert.Equal(EstadoConsulta.Incompleto, r.Estado);
        Assert.Empty(r.Pedidos); // no entrega listado parcial como definitivo
        Assert.Contains("totales", r.Mensaje!, StringComparison.OrdinalIgnoreCase);
    }

    // ==================== 3. ESTADOS DESCONOCIDOS Y LOG SANITIZADO ====================

    [Fact]
    public async Task EstadosDesconocidosVaciosYRespuestasIncompletas_NoAsumenEnviadoNiSumanATotales_YLogSinCredenciales()
    {
        var logger = new LoggerCaptura<PedidoServiceApi>();
        var idDesconocido = Guid.NewGuid();
        var idVacio = Guid.NewGuid();
        var idIncompleto = Guid.NewGuid();
        var idValido = Guid.NewGuid();
        var ctx = ContextoValido();

        var payload = new object[]
        {
            PedidoJson(idDesconocido, "QR-DESC00000001", 40.00m, "en_revision_interna", "pago_diferido"),
            PedidoJson(idVacio, "QR-VACI00000002", 30.00m, "", null),
            new { id = idIncompleto, numero = (string?)null, total = (decimal?)null, estado = "Aceptado", estadoPago = "Pagado" },
            PedidoJson(idValido, "QR-VALI00000004", 25.00m, "Aceptado", "PendienteEnCaja"),
        };

        var api = new ManejadorFalso(_ => JsonResp(HttpStatusCode.OK, payload));
        var servicio = new PedidoServiceApi(Soporte.Cliente(api), logger);

        var lista = await servicio.ListarPropiosAsync(ctx, ctx.SesionComensalId!.Value);
        Assert.Equal(4, lista.Count);

        var pDesc = lista.Single(p => p.Id == idDesconocido);
        Assert.Equal(EstadoPedido.Desconocido, pDesc.Estado);
        Assert.Equal(EstadoPago.Desconocido, pDesc.EstadoPago);
        Assert.True(pDesc.TieneEstadoDesconocido);
        Assert.False(pDesc.EsFinal);
        Assert.False(pDesc.PendienteDePago);
        Assert.False(pDesc.ConfirmadoPagado);
        Assert.Contains("verificación", TextosPedido.Estado(pDesc.Estado), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("verificación", TextosPedido.Pago(pDesc, esSimulado: false), StringComparison.OrdinalIgnoreCase);

        var pVac = lista.Single(p => p.Id == idVacio);
        Assert.Equal(EstadoPedido.Desconocido, pVac.Estado);
        Assert.Equal(EstadoPago.Desconocido, pVac.EstadoPago);

        var pInc = lista.Single(p => p.Id == idIncompleto);
        Assert.Equal(EstadoPedido.Desconocido, pInc.Estado);
        Assert.Equal(EstadoPago.Desconocido, pInc.EstadoPago);

        // Solo el pedido válido con estado conocido se suma a los totales.
        Assert.Equal(25.00m, lista.Where(p => p.PendienteDePago).Sum(p => p.Total));
        Assert.Equal(0.00m, lista.Where(p => p.ConfirmadoPagado).Sum(p => p.Total));

        // Log registra incidencias en Warning sin exponer Bearer ni QR.
        Assert.NotEmpty(logger.Mensajes);
        Assert.All(logger.Mensajes, m =>
        {
            Assert.Equal(LogLevel.Warning, m.Nivel);
            Assert.DoesNotContain(ctx.TokenComensal!, m.Texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(QrCentro, m.Texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Bearer", m.Texto, StringComparison.OrdinalIgnoreCase);
        });

        // SanitizarParaLog redacta cadenas tipo token/Bearer.
        Assert.Equal("[REDACTADO]", PedidoServiceApi.SanitizarParaLog("Bearer secreto123"));
        Assert.Equal("[REDACTADO]", PedidoServiceApi.SanitizarParaLog(ctx.TokenComensal));
        Assert.Equal("(vacio)", PedidoServiceApi.SanitizarParaLog("   "));
    }

    // ==================== SOPORTE ====================

    private static ContextoMesa ContextoValido() => new(
        QrCentro, SucursalCentro, "Sede Centro", MesaCentro01, "Salón Principal", 1,
        DateTimeOffset.UtcNow.AddHours(2), Guid.NewGuid(), default, Guid.NewGuid(),
        TokenComensal: Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));

    private static object CartaBasica() => new
    {
        sucursalId = SucursalCentro, version = 1L, moneda = "PEN", restauranteDisponible = true,
        categorias = new[] { new { id = CatPlatos, nombre = "Platos" } },
        productos = new[] { new { id = ProdLomo, categoriaId = CatPlatos, nombre = "Lomo saltado", descripcion = "Clásico", imagenUrl = (string?)null, precio = 25.00m, disponible = true, publicado = true } },
    };

    private static object PedidoJson(Guid id, string numero, decimal total, string? estado, string? estadoPago) => new
    {
        id, numero, sucursalId = SucursalCentro, sede = "Sede Centro", mesaNumero = 1,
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
        public int TotalPeticiones { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            TotalPeticiones++;
            return responder(request, ct);
        }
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
