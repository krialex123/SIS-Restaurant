using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>
/// Pruebas automatizadas de la Fase 2 · Entrega 3 (adaptadores HTTP reales contra contrato exacto de src/api):
/// QR y sucursales, 4 comensales aislados, privacidad, conexión/reintentos/idempotencia, carta modificada (409),
/// caja (aceptar/rechazar/cancelado/finalizado) y regresión de modos Api/Simulado.
/// </summary>
public class EntregaTresApiTests
{
    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);

    private static readonly Guid SalonCentro = Guid.Parse("01a0f80c-432c-4b55-9ab3-f595c95d73fc");
    private static readonly Guid SucursalCentro = Guid.Parse("550e8400-e29b-41d4-a716-446655440001");
    private static readonly Guid SucursalNorte = Guid.Parse("550e8400-e29b-41d4-a716-446655440002");
    private static readonly Guid MesaCentro01 = Guid.Parse("550e8400-e29b-41d4-a717-000000000001");
    private static readonly Guid MesaNorte01 = Guid.Parse("550e8400-e29b-41d4-a717-000000000101");
    private static readonly Guid CatPlatos = Guid.Parse("550e8400-e29b-41d4-a716-446655440010");
    private static readonly Guid ProdLomo = Guid.Parse("550e8400-e29b-41d4-a716-446655440011");
    private static readonly Guid ProdAji = Guid.Parse("550e8400-e29b-41d4-a716-446655440014");
    private static readonly Guid ProdCevicheNorte = Guid.Parse("550e8400-e29b-41d4-a716-446655440021");

    private const string QrCentro01 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string QrNorte01 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string QrRevocado = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";
    private const string QrSinAtencion = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";

    // ==================== 1. QR Y SUCURSALES ====================

    [Fact]
    public async Task DosMesasMismoNumeroEnDistintasSedes_DevuelvenSalonCartaYPreciosPropios()
    {
        var api = new ServidorApiFiel();
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var almacen = new SesionAlmacenMemoria();
        var mesaState = new MesaState(almacen, reloj);
        var mesas = new MesaServiceApi(Soporte.Cliente(api), reloj, () => mesaState.Contexto);
        var catalogo = new CatalogoServiceApi(Soporte.Cliente(api),
            s => mesaState.Contexto is { } c && c.SucursalId == s ? c.Token : null, reloj);

        var rCentro = await mesas.ValidarAsync(QrCentro01);
        Assert.Equal(EstadoQr.Valido, rCentro.Estado);
        Assert.Equal("Sede Centro", rCentro.Contexto!.Sede);
        Assert.Equal("Salón Principal", rCentro.Contexto.Salon);
        Assert.Equal(SalonCentro, rCentro.Contexto.SalonId);
        Assert.Equal(1, rCentro.Contexto.Numero);
        Assert.NotEqual(QrCentro01, rCentro.Contexto.TokenComensal);
        await mesaState.EstablecerAsync(rCentro.Contexto);
        var cartaCentro = await catalogo.ObtenerCartaAsync(SucursalCentro);
        Assert.Equal(25.00m, cartaCentro.Productos.Single(p => p.Id == ProdLomo).Precio);
        Assert.DoesNotContain(cartaCentro.Productos, p => p.Id == ProdCevicheNorte);

        var rNorte = await mesas.ValidarAsync(QrNorte01);
        Assert.Equal(EstadoQr.Valido, rNorte.Estado);
        Assert.Equal("Sede Norte", rNorte.Contexto!.Sede);
        Assert.Equal("Terraza Norte", rNorte.Contexto.Salon);
        Assert.Equal(1, rNorte.Contexto.Numero);
        await mesaState.EstablecerAsync(rNorte.Contexto);
        var cartaNorte = await catalogo.ObtenerCartaAsync(SucursalNorte);
        Assert.Equal(29.50m, cartaNorte.Productos.Single(p => p.Id == ProdLomo).Precio);
        Assert.Contains(cartaNorte.Productos, p => p.Id == ProdCevicheNorte);
        Assert.Equal(5_000_000_001L, cartaNorte.Version);
    }

    [Fact]
    public async Task QrRevocadoInvalidoYMesaNoHabilitada_DevuelvenEstadosExactos()
    {
        var api = new ServidorApiFiel();
        var mesas = new MesaServiceApi(Soporte.Cliente(api));

        Assert.Equal(EstadoQr.Revocado, (await mesas.ValidarAsync(QrRevocado)).Estado);
        Assert.Equal(EstadoQr.Invalido, (await mesas.ValidarAsync("no-es-hex")).Estado);
        Assert.Equal(EstadoQr.Invalido, (await mesas.ValidarAsync("0000000000000000000000000000000000000000000000000000000000000000")).Estado);

        var noHab = await mesas.ValidarAsync(QrSinAtencion);
        Assert.Equal(EstadoQr.MesaNoHabilitada, noHab.Estado);
        Assert.True(MensajesQr.PermiteReintentar(noHab.Estado));
        Assert.Contains("personal", MensajesQr.Detalle(noHab.Estado), StringComparison.OrdinalIgnoreCase);

        // Cuando caja habilita la atención en esa mesa, el reintento funciona.
        api.HabilitarMesa(QrSinAtencion);
        var yaHab = await mesas.ValidarAsync(QrSinAtencion);
        Assert.Equal(EstadoQr.Valido, yaHab.Estado);
    }

    [Fact]
    public async Task RefrescarCartaYReescanearMismoQr_ReutilizanSesionYNoCreanOtra()
    {
        var api = new ServidorApiFiel();
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var mesaState = new MesaState(new SesionAlmacenMemoria(), reloj);
        var mesas = new MesaServiceApi(Soporte.Cliente(api), reloj, () => mesaState.Contexto);
        var catalogo = new CatalogoServiceApi(Soporte.Cliente(api),
            s => mesaState.Contexto is { } c && c.SucursalId == s ? c.Token : null, reloj);

        var primera = (await mesas.ValidarAsync(QrCentro01)).Contexto!;
        await mesaState.EstablecerAsync(primera);
        _ = await catalogo.ObtenerCartaAsync(SucursalCentro);
        _ = await catalogo.ObtenerCartaSinCacheAsync(SucursalCentro);

        var segunda = (await mesas.ValidarAsync(QrCentro01, primera.Identidad)).Contexto!;

        Assert.Equal(primera.SesionMesaId, segunda.SesionMesaId);
        Assert.Equal(primera.SesionComensalId, segunda.SesionComensalId);
        Assert.Equal(primera.TokenComensal, segunda.TokenComensal);
        Assert.Equal(1, api.ContarLlamadas("/api/v1/public/mesa/sesion"));
        Assert.Equal(2, api.ContarLlamadas("/api/v1/public/carta/mesa"));
    }

    [Fact]
    public async Task QrRevocadoDuranteNavegacion_DetieneCartaYPideReescanear()
    {
        var api = new ServidorApiFiel();
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        var mesaState = new MesaState(new SesionAlmacenMemoria(), reloj);
        var mesas = new MesaServiceApi(Soporte.Cliente(api), reloj, () => mesaState.Contexto);
        var catalogo = new CatalogoServiceApi(Soporte.Cliente(api),
            s => mesaState.Contexto is { } c && c.SucursalId == s ? c.Token : null, reloj);
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        var reval = new RevalidacionCartaState(catalogo, carrito);

        await mesaState.EstablecerAsync((await mesas.ValidarAsync(QrCentro01)).Contexto!);
        Assert.True(await reval.RevalidarAsync(SucursalCentro));

        api.RevocarQr(QrCentro01);
        Assert.False(await reval.RevalidarAntesDeEnviarAsync(SucursalCentro));
        Assert.Equal(EstadoCarta.SesionInvalida, reval.Estado);
        Assert.Equal(MotivoBloqueo.SesionVencida, ReglasConfirmacion.Evaluar(carrito, mesaState, reval));
    }

    // ==================== 2. CUATRO COMENSALES AISLADOS ====================

    [Fact]
    public async Task CuatroComensalesEnMismaMesa_CompartenAtencionYAislanSusPedidos()
    {
        var api = new ServidorApiFiel();
        var clientes = Enumerable.Range(0, 4).Select(_ => CrearCliente(api)).ToArray();

        foreach (var c in clientes)
        {
            await c.EscanearAsync(QrCentro01);
        }

        // Todos comparten la misma SesionMesaId, pero tienen 4 SesionComensalId y 4 Bearer distintos (ninguno es el QR).
        var atencion = clientes[0].Mesa.Contexto!.SesionMesaId;
        Assert.All(clientes, c => Assert.Equal(atencion, c.Mesa.Contexto!.SesionMesaId));
        Assert.Equal(4, clientes.Select(c => c.Mesa.Contexto!.SesionComensalId).Distinct().Count());
        Assert.Equal(4, clientes.Select(c => c.Mesa.Contexto!.TokenComensal).Distinct().Count());
        Assert.All(clientes, c => Assert.NotEqual(QrCentro01, c.Mesa.Contexto!.TokenComensal));

        // Cada comensal envía 1 pedido.
        foreach (var c in clientes)
        {
            c.AgregarLomo(1);
            var r = await c.Envio.ConfirmarAsync();
            Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
        }

        // Comensal A hace una segunda ronda con su misma sesión.
        clientes[0].AgregarAji(2);
        var ronda2 = await clientes[0].Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, ronda2.Estado);

        var listaA = await clientes[0].Envio.ListarAsync();
        Assert.Equal(2, listaA.Pedidos.Count);
        Assert.Equal(ronda2.Pedido!.Id, listaA.Pedidos[0].Id); // recientes primero

        for (var i = 1; i < 4; i++)
        {
            var listaOtro = await clientes[i].Envio.ListarAsync();
            Assert.Single(listaOtro.Pedidos);
        }
    }

    // ==================== 3. PRIVACIDAD Y NUEVA ATENCIÓN ====================

    [Fact]
    public async Task Privacidad_ComensalBNoPuedeConsultarPedidoDeA_YNuevaAtencionNoHeredaHistorial()
    {
        var api = new ServidorApiFiel();
        var comensalA = CrearCliente(api);
        var comensalB = CrearCliente(api);
        await comensalA.EscanearAsync(QrCentro01);
        await comensalB.EscanearAsync(QrCentro01);

        comensalA.AgregarLomo(1);
        var pedidoA = (await comensalA.Envio.ConfirmarAsync()).Pedido!;

        // B intenta consultar el ID de A -> 404 (NoEncontrado) sin exponer detalles.
        var consultaB = await comensalB.Envio.ConsultarAsync(pedidoA.Id);
        Assert.Equal(EstadoConsulta.NoEncontrado, consultaB.Estado);
        Assert.Null(consultaB.Pedido);

        // B aún no pide -> GET /pedidos devuelve [] válido y excluye a A.
        var listaB = await comensalB.Envio.ListarAsync();
        Assert.Empty(listaB.Pedidos);

        var sesionAnteriorA = comensalA.Mesa.Contexto!.SesionMesaId;

        // Caja cierra la atención y abre una nueva en la misma mesa.
        api.CerrarYAbrirNuevaAtencion(QrCentro01);

        // Token viejo de A recibe 401 -> SesionInvalida, limpia sesión local y oculta historial.
        var listaAVieja = await comensalA.Envio.ListarAsync();
        Assert.Equal(EstadoConsulta.SesionInvalida, listaAVieja.Estado);
        Assert.Empty(listaAVieja.Pedidos);
        Assert.Null(comensalA.Mesa.Contexto);

        // Nuevo comensal en la nueva atención no ve nada de la atención anterior.
        var nuevo = CrearCliente(api);
        await nuevo.EscanearAsync(QrCentro01);
        Assert.NotEqual(sesionAnteriorA, nuevo.Mesa.Contexto!.SesionMesaId);
        Assert.Empty((await nuevo.Envio.ListarAsync()).Pedidos);
    }

    [Fact]
    public async Task PedidoServiceApi_NuncaUsaQrComoBearerSiFaltaTokenComensal()
    {
        var api = new ServidorApiFiel();
        var servicio = new PedidoServiceApi(Soporte.Cliente(api));
        var contextoSinBearer = new ContextoMesa(
            QrCentro01, SucursalCentro, "Sede Centro", MesaCentro01, "Salón Principal", 1,
            DateTimeOffset.UtcNow.AddHours(2), Guid.NewGuid(), default, Guid.NewGuid(), TokenComensal: null);
        var solicitud = new SolicitudPedido(contextoSinBearer.SesionMesaId!.Value, contextoSinBearer.SesionComensalId!.Value,
            1, MediosPago.Caja, null, [new LineaSolicitudPedido(ProdLomo, 1, null)]);

        var envio = await servicio.EnviarAsync(contextoSinBearer, solicitud, Guid.NewGuid().ToString("D"));
        Assert.Equal(EstadoEnvio.SesionInvalida, envio.Estado);
        await Assert.ThrowsAsync<SesionPedidoInvalidaException>(() => servicio.ListarPropiosAsync(contextoSinBearer, contextoSinBearer.SesionComensalId!.Value));
        Assert.Equal(0, api.ContarLlamadas("/api/v1/public/pedidos"));
    }

    // ==================== 4. CONEXIÓN, REINTENTOS E IDEMPOTENCIA ====================

    [Fact]
    public async Task Fallo503TrasRegistrarYReintento_UsaMismaClaveYNoDuplica()
    {
        var api = new ServidorApiFiel { Simular503DespuesDeRegistrar = true };
        var cliente = CrearCliente(api);
        await cliente.EscanearAsync(QrCentro01);
        cliente.AgregarLomo(2);

        // 1er intento: el servidor registra el pedido pero la respuesta se corta con 503.
        var primero = await cliente.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, primero.Estado);
        Assert.NotNull(cliente.Envio.Pendiente);
        var claveOriginal = cliente.Envio.Pendiente!.ClaveIdempotencia;
        Assert.True(Guid.TryParseExact(claveOriginal, "D", out _));

        // 2do intento (reintento tras recarga): misma clave y cuerpo -> 200 OK, un solo pedido en servidor.
        api.Simular503DespuesDeRegistrar = false;
        var segundo = await cliente.Envio.ReintentarAsync(automatico: true);
        Assert.Equal(EstadoConfirmacion.Enviado, segundo.Estado);
        Assert.Null(cliente.Envio.Pendiente);
        Assert.Equal(50.00m, segundo.Pedido!.Total);
        Assert.Equal(1, api.TotalPedidosRegistrados);
        Assert.Contains("no se duplicó", segundo.Mensaje, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConflictoIdempotencia409_DetieneReenvioYConservaCarrito()
    {
        var api = new ServidorApiFiel();
        var cliente = CrearCliente(api);
        await cliente.EscanearAsync(QrCentro01);
        var ctx = cliente.Mesa.Contexto!;
        var clave = Guid.NewGuid().ToString("D");

        var p1 = new SolicitudPedido(ctx.SesionMesaId!.Value, ctx.SesionComensalId!.Value, 1, MediosPago.Caja, null,
            [new LineaSolicitudPedido(ProdLomo, 1, null)]);
        var p2 = p1 with { Lineas = [new LineaSolicitudPedido(ProdAji, 2, null)] };

        var r1 = await cliente.PedidosApi.EnviarAsync(ctx, p1, clave);
        Assert.Equal(EstadoEnvio.Registrado, r1.Estado);

        var r2 = await cliente.PedidosApi.EnviarAsync(ctx, p2, clave);
        Assert.Equal(EstadoEnvio.ConflictoIdempotencia, r2.Estado);
        Assert.Contains("caja", r2.Mensaje!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AlmacenBloqueado_DetieneEnvioYSinLlamadaHttp()
    {
        var api = new ServidorApiFiel();
        var almacen = new AlmacenControlable();
        var cliente = CrearCliente(api, almacen);
        await cliente.EscanearAsync(QrCentro01);
        cliente.AgregarLomo(1);

        almacen.FallaAlEscribir = true;
        var r = await cliente.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.SinRespaldo, r.Estado);
        Assert.False(cliente.Carrito.Vacio);
        Assert.Equal(0, api.ContarLlamadas("/api/v1/public/pedidos"));
    }

    [Fact]
    public async Task DobleToque_IgnoraSegundoClicYEnviaUnaSolaVez()
    {
        var tcs = new TaskCompletionSource();
        var api = new ServidorApiFiel { EsperaEnRegistrar = tcs.Task };
        var cliente = CrearCliente(api);
        await cliente.EscanearAsync(QrCentro01);
        cliente.AgregarLomo(1);

        var primero = cliente.Envio.ConfirmarAsync();
        var segundo = await cliente.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.EnCurso, segundo.Estado);
        tcs.SetResult();
        var rPrimero = await primero;
        Assert.Equal(EstadoConfirmacion.Enviado, rPrimero.Estado);
        Assert.Equal(1, api.TotalPedidosRegistrados);
    }

    [Fact]
    public async Task CierreDePestana_LocalStorageNoGuardaBearerNiQr_YNoAtribuyeAvisosAjenos()
    {
        var api = new ServidorApiFiel { Simular503DespuesDeRegistrar = true };
        var local = new AlmacenLocalInspeccionable();
        var clienteA = CrearCliente(api, almacenLocal: local);
        await clienteA.EscanearAsync(QrCentro01);
        clienteA.AgregarLomo(1);
        _ = await clienteA.Envio.ConfirmarAsync();

        // Verifica que localStorage NO contenga el QR en claro ni el Bearer de A.
        Assert.DoesNotContain(local.Datos.Values, v => v.Contains(QrCentro01, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(local.Datos.Values, v => v.Contains(clienteA.Mesa.Contexto!.TokenComensal!, StringComparison.OrdinalIgnoreCase));

        // Comensal B abre en el mismo dispositivo compartido con sessionStorage limpio (nueva pestaña).
        api.Simular503DespuesDeRegistrar = false;
        var clienteB = CrearCliente(api, almacenLocal: local);
        await clienteB.EscanearAsync(QrCentro01);
        Assert.Null(clienteB.Envio.AvisoTrasCierre); // no ve aviso de A ni queda bloqueado

        clienteB.AgregarAji(1);
        var rB = await clienteB.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, rB.Estado);
    }

    // ==================== 5. CARTA MODIFICADA (409) Y VALIDACIONES ====================

    [Fact]
    public async Task CartaCambiada409_RevalidaMuestraCambiosYReenviaConNuevaClaveYTotalDelServidor()
    {
        var api = new ServidorApiFiel();
        var cliente = CrearCliente(api);
        await cliente.EscanearAsync(QrCentro01);
        cliente.AgregarLomo(1);
        cliente.AgregarAji(1);

        // El servidor cambia el precio de Lomo (25 -> 28) y agota Ají justo antes de enviar.
        api.CambiarCartaCentro(version: 2, precioLomo: 28.00m, ajiDisponible: false);

        // Revalidación previa al envío detecta los cambios y bloquea hasta aceptar/retirar; también probamos 409 directo.
        var clave1 = Guid.NewGuid().ToString("D");
        var ctx = cliente.Mesa.Contexto!;
        var r409 = await cliente.PedidosApi.EnviarAsync(ctx,
            new SolicitudPedido(ctx.SesionMesaId!.Value, ctx.SesionComensalId!.Value, 1, MediosPago.Caja, null,
                [new LineaSolicitudPedido(ProdLomo, 1, null), new LineaSolicitudPedido(ProdAji, 1, null)]),
            clave1);

        Assert.Equal(EstadoEnvio.CartaCambiada, r409.Estado);
        Assert.Equal(2, r409.Cambios!.Count);
        Assert.Contains(r409.Cambios, c => c.ProductoId == ProdLomo && c.PrecioNuevo == 28.00m && c.Disponible);
        Assert.Contains(r409.Cambios, c => c.ProductoId == ProdAji && !c.Disponible);

        // Ahora desde el flujo completo: revalida, retira agotado, acepta precio nuevo y confirma con nueva clave.
        var bloqueado = await cliente.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Bloqueado, bloqueado.Estado);
        cliente.Carrito.QuitarNoDisponibles();
        cliente.Carrito.AceptarCambiosDePrecio();

        var confirmado = await cliente.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, confirmado.Estado);
        Assert.Equal(28.00m, confirmado.Pedido!.Total); // total calculado por el servidor
        Assert.NotEqual(clave1, api.UltimaClaveIdempotencia);

        // Otra sede conserva su propia carta intacta.
        var clienteNorte = CrearCliente(api);
        await clienteNorte.EscanearAsync(QrNorte01);
        Assert.Equal(29.50m, clienteNorte.Reval.Carta!.Productos.Single(p => p.Id == ProdLomo).Precio);
    }

    [Fact]
    public async Task PedidoServiceApi_CombinaLineasIdenticasYValidaReglas()
    {
        var api = new ServidorApiFiel();
        var cliente = CrearCliente(api);
        await cliente.EscanearAsync(QrCentro01);
        var ctx = cliente.Mesa.Contexto!;

        // Dos líneas con mismo producto y observación idéntica tras trim se combinan en 1 línea de cantidad 3.
        var solicitud = new SolicitudPedido(ctx.SesionMesaId!.Value, ctx.SesionComensalId!.Value, 1, MediosPago.Caja, "  sin picante ",
            [
                new LineaSolicitudPedido(ProdLomo, 1, " sin cebolla "),
                new LineaSolicitudPedido(ProdLomo, 2, "sin cebolla"),
            ]);
        var ok = await cliente.PedidosApi.EnviarAsync(ctx, solicitud, Guid.NewGuid().ToString("D"));
        Assert.Equal(EstadoEnvio.Registrado, ok.Estado);
        var linea = Assert.Single(ok.Pedido!.Lineas);
        Assert.Equal(3, linea.Cantidad);
        Assert.Equal(75.00m, ok.Pedido.Total);

        // Más de 20 unidades por línea -> Invalido local sin golpear al servidor.
        var llamadasAntes = api.ContarLlamadas("/api/v1/public/pedidos");
        var exceso = await cliente.PedidosApi.EnviarAsync(ctx,
            solicitud with { Lineas = [new LineaSolicitudPedido(ProdLomo, 21, null)] },
            Guid.NewGuid().ToString("D"));
        Assert.Equal(EstadoEnvio.Invalido, exceso.Estado);
        Assert.Equal(llamadasAntes, api.ContarLlamadas("/api/v1/public/pedidos"));

        // Comentario > 140 caracteres -> Invalido local.
        var largo = await cliente.PedidosApi.EnviarAsync(ctx,
            solicitud with { Comentario = new string('x', 141) },
            Guid.NewGuid().ToString("D"));
        Assert.Equal(EstadoEnvio.Invalido, largo.Estado);
    }

    // ==================== 6. CAJA, ESTADOS Y REGRESIÓN ====================

    [Fact]
    public async Task CajaAceptaYRechazaPedidos_AceptadoNoEsPagado_YRechazadoPermiteCopiarSinReenviar()
    {
        var api = new ServidorApiFiel();
        var cliente = CrearCliente(api);
        await cliente.EscanearAsync(QrCentro01);

        cliente.AgregarLomo(1);
        var p1 = (await cliente.Envio.ConfirmarAsync()).Pedido!;
        cliente.AgregarAji(1);
        var p2 = (await cliente.Envio.ConfirmarAsync()).Pedido!;

        api.DecidirPedido(p1.Id, aceptar: true, motivo: null);
        api.DecidirPedido(p2.Id, aceptar: false, motivo: "Sin stock en cocina");

        var c1 = (await cliente.Envio.ConsultarAsync(p1.Id)).Pedido!;
        var c2 = (await cliente.Envio.ConsultarAsync(p2.Id)).Pedido!;

        Assert.Equal(p1.Numero, c1.Numero);
        Assert.Equal(EstadoPedido.Aceptado, c1.Estado);
        Assert.Equal(EstadoPago.PendienteEnCaja, c1.EstadoPago); // aceptar NO marca pagado
        Assert.False(c1.EsFinal);
        Assert.True(c1.PendienteDePago);

        Assert.Equal(p2.Numero, c2.Numero);
        Assert.Equal(EstadoPedido.Rechazado, c2.Estado);
        Assert.Equal("Sin stock en cocina", c2.MotivoRechazo);
        Assert.True(c2.EsFinal);
        Assert.False(c2.PendienteDePago);

        // Editar una copia del pedido rechazado carga el carrito pero NO envía nada automáticamente.
        var pedidosAntes = api.TotalPedidosRegistrados;
        var copia = await cliente.Envio.CopiarAlCarritoAsync(c2);
        Assert.NotNull(copia);
        Assert.Equal(1, copia!.Agregadas);
        Assert.Equal(pedidosAntes, api.TotalPedidosRegistrados);
    }

    [Fact]
    public void EstadosTerminalesYPago_ManejanCanceladoFinalizadoYEntregadoSinPagar()
    {
        var basePedido = new PedidoDto(
            Guid.NewGuid(), "QR-123456789012", SucursalCentro, "Sede Centro", 1,
            DateTimeOffset.UtcNow, "PEN", 25.00m, "caja",
            EstadoPedido.Entregado, EstadoPago.PendienteEnCaja, null, null,
            [new LineaPedidoDto(ProdLomo, "Lomo saltado", 1, 25.00m, null)]);

        // Entregado sin pagar: NO es final, conserva visible la diferencia de pago pendiente.
        Assert.False(basePedido.EsFinal);
        Assert.True(basePedido.PendienteDePago);
        Assert.Contains("pago pendiente", TextosPedido.Pago(basePedido, esSimulado: false), StringComparison.OrdinalIgnoreCase);

        // Entregado y pagado: ES final y no lleva "(DEMO)" en modo API.
        var entregadoPagado = basePedido with { EstadoPago = EstadoPago.Pagado };
        Assert.True(entregadoPagado.EsFinal);
        Assert.DoesNotContain("DEMO", TextosPedido.Pago(entregadoPagado, esSimulado: false), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DEMO", TextosPedido.Pago(entregadoPagado, esSimulado: true), StringComparison.OrdinalIgnoreCase);

        // Cancelado y Finalizado: terminales.
        var cancelado = basePedido with { Estado = EstadoPedido.Cancelado };
        Assert.True(cancelado.EsFinal);
        Assert.False(cancelado.PendienteDePago);

        var finalizadoPendiente = basePedido with { Estado = EstadoPedido.Finalizado, EstadoPago = EstadoPago.PendienteEnCaja };
        Assert.True(finalizadoPendiente.EsFinal);
        Assert.True(finalizadoPendiente.PendienteDePago);
        Assert.Contains("pago pendiente", TextosPedido.Pago(finalizadoPendiente, esSimulado: false), StringComparison.OrdinalIgnoreCase);

        // Parseo de estados reales del API.
        Assert.Equal(EstadoPedido.Enviado, PedidoServiceApi.ParsearEstadoPedido("pendienteAceptacion"));
        Assert.Equal(EstadoPedido.Cancelado, PedidoServiceApi.ParsearEstadoPedido("Cancelado"));
        Assert.Equal(EstadoPedido.Finalizado, PedidoServiceApi.ParsearEstadoPedido("finalizado"));
    }

    // ==================== SOPORTE DE PRUEBAS ====================

    private static ClienteApi CrearCliente(
        ServidorApiFiel api,
        ISesionAlmacen? almacen = null,
        IAlmacenLocal? almacenLocal = null)
    {
        var reloj = new RelojFalso(DateTimeOffset.UtcNow);
        almacen ??= new SesionAlmacenMemoria();
        var mesa = new MesaState(almacen, reloj, almacenLocal);
        var mesasApi = new MesaServiceApi(Soporte.Cliente(api), reloj, () => mesa.Contexto);
        var catalogoApi = new CatalogoServiceApi(Soporte.Cliente(api),
            s => mesa.Contexto is { } c && c.SucursalId == s ? c.Token : null, reloj);
        var pedidosApi = new PedidoServiceApi(Soporte.Cliente(api));
        var carrito = new CarritoState(almacen);
        var reval = new RevalidacionCartaState(catalogoApi, carrito);
        var envio = new EnvioPedidoState(almacen, pedidosApi, carrito, mesa, reval, reloj, almacenLocal);
        return new ClienteApi(mesa, mesasApi, catalogoApi, pedidosApi, carrito, reval, envio);
    }

    private sealed class ClienteApi(
        MesaState mesa,
        MesaServiceApi mesasApi,
        CatalogoServiceApi catalogoApi,
        PedidoServiceApi pedidosApi,
        CarritoState carrito,
        RevalidacionCartaState reval,
        EnvioPedidoState envio)
    {
        public MesaState Mesa { get; } = mesa;
        public MesaServiceApi MesasApi { get; } = mesasApi;
        public CatalogoServiceApi CatalogoApi { get; } = catalogoApi;
        public PedidoServiceApi PedidosApi { get; } = pedidosApi;
        public CarritoState Carrito { get; } = carrito;
        public RevalidacionCartaState Reval { get; } = reval;
        public EnvioPedidoState Envio { get; } = envio;

        public async Task EscanearAsync(string qr)
        {
            var r = await MesasApi.ValidarAsync(qr, Mesa.IdentidadPara(qr));
            Assert.Equal(EstadoQr.Valido, r.Estado);
            Carrito.AsignarMesa(r.Contexto!.Clave, r.Contexto.SesionComensalId);
            await Mesa.EstablecerAsync(r.Contexto);
            Assert.True(await Reval.RevalidarAsync(r.Contexto.SucursalId));
        }

        public void AgregarLomo(int cantidad)
            => Assert.Equal(ResultadoAgregar.Agregado, Carrito.Agregar(Reval.Carta!.Productos.Single(p => p.Id == ProdLomo), cantidad));

        public void AgregarAji(int cantidad)
            => Assert.Equal(ResultadoAgregar.Agregado, Carrito.Agregar(Reval.Carta!.Productos.Single(p => p.Id == ProdAji), cantidad));
    }

    private sealed class AlmacenControlable : ISesionAlmacen
    {
        private readonly Dictionary<string, string> _datos = new(StringComparer.Ordinal);
        public bool FallaAlEscribir { get; set; }

        public Task<string?> LeerAsync(string clave) => Task.FromResult(_datos.GetValueOrDefault(clave));
        public Task GuardarAsync(string clave, string valor)
        {
            if (FallaAlEscribir) throw new AlmacenSesionException("Almacenamiento bloqueado");
            _datos[clave] = valor;
            return Task.CompletedTask;
        }
        public Task EliminarAsync(string clave)
        {
            _datos.Remove(clave);
            return Task.CompletedTask;
        }
    }

    private sealed class AlmacenLocalInspeccionable : IAlmacenLocal
    {
        public Dictionary<string, string> Datos { get; } = new(StringComparer.Ordinal);
        public Task<string?> LeerAsync(string clave) => Task.FromResult(Datos.GetValueOrDefault(clave));
        public Task GuardarAsync(string clave, string valor)
        {
            Datos[clave] = valor;
            return Task.CompletedTask;
        }
        public Task EliminarAsync(string clave)
        {
            Datos.Remove(clave);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Simulador HTTP fiel al contrato exacto de src/api (MesaEndpoints y PedidoEndpoints).
    /// </summary>
    private sealed class ServidorApiFiel : HttpMessageHandler
    {
        private sealed record MesaConfig(Guid SucursalId, string Sede, Guid MesaId, string Salon, int Numero, string Moneda);
        private sealed class EstadoMesa(MesaConfig config, Guid? sesionMesaId, bool revocado)
        {
            public MesaConfig Config { get; } = config;
            public Guid? SesionMesaId { get; set; } = sesionMesaId;
            public bool Revocado { get; set; } = revocado;
        }

        private sealed record SesionReg(string Qr, Guid SucursalId, string Sede, int MesaNumero, string Moneda, Guid SesionMesaId, Guid ComensalId, DateTimeOffset VenceUtc);
        private sealed class PedidoReg
        {
            public required Guid Id { get; init; }
            public required string Numero { get; init; }
            public required Guid SucursalId { get; init; }
            public required string Sede { get; init; }
            public required int MesaNumero { get; init; }
            public required Guid SesionMesaId { get; init; }
            public required Guid ComensalId { get; init; }
            public required DateTimeOffset CreadoUtc { get; init; }
            public required string Moneda { get; init; }
            public required decimal Total { get; init; }
            public required string MedioPago { get; init; }
            public string Estado { get; set; } = "Enviado";
            public string EstadoPago { get; set; } = "PendienteEnCaja";
            public string? MotivoRechazo { get; set; }
            public string? Comentario { get; init; }
            public required List<LineaReg> Lineas { get; init; }
        }

        private sealed record LineaReg(Guid ProductoId, string Nombre, int Cantidad, decimal PrecioUnitario, string? Observacion, decimal Subtotal);

        private readonly Dictionary<string, EstadoMesa> _mesas;
        private readonly Dictionary<Guid, (long Version, List<ProductoDto> Productos)> _cartas;
        private readonly Dictionary<string, SesionReg> _sesiones = new(StringComparer.Ordinal);
        private readonly Dictionary<(Guid ComensalId, Guid Clave), (byte[] Huella, Guid PedidoId)> _idempotencia = [];
        private readonly List<PedidoReg> _pedidos = [];
        private readonly List<string> _rutas = [];
        private int _seq;

        public bool Simular503DespuesDeRegistrar { get; set; }
        public Task? EsperaEnRegistrar { get; set; }
        public string? UltimaClaveIdempotencia { get; private set; }
        public int TotalPedidosRegistrados => _pedidos.Count;

        public ServidorApiFiel()
        {
            _mesas = new(StringComparer.Ordinal)
            {
                [QrCentro01] = new(new(SucursalCentro, "Sede Centro", MesaCentro01, "Salón Principal", 1, "PEN"), Guid.NewGuid(), false),
                [QrNorte01] = new(new(SucursalNorte, "Sede Norte", MesaNorte01, "Terraza Norte", 1, "PEN"), Guid.NewGuid(), false),
                [QrRevocado] = new(new(SucursalCentro, "Sede Centro", MesaCentro01, "Salón Principal", 2, "PEN"), Guid.NewGuid(), true),
                [QrSinAtencion] = new(new(SucursalCentro, "Sede Centro", MesaCentro01, "Salón Principal", 3, "PEN"), null, false),
            };

            _cartas = new()
            {
                [SucursalCentro] = (1L, [
                    new ProductoDto(ProdLomo, CatPlatos, "Lomo saltado", "Clásico", null, 25.00m, true, true),
                    new ProductoDto(ProdAji, CatPlatos, "Ají de gallina", "Con arroz", null, 20.00m, true, true),
                ]),
                [SucursalNorte] = (5_000_000_001L, [
                    new ProductoDto(ProdLomo, CatPlatos, "Lomo saltado", "Norte", null, 29.50m, true, true),
                    new ProductoDto(ProdCevicheNorte, CatPlatos, "Ceviche norteño", "Fresco", null, 32.00m, true, true),
                ]),
            };
        }

        public int ContarLlamadas(string rutaExacta) => _rutas.Count(r => r == rutaExacta);
        public void RevocarQr(string qr) => _mesas[qr].Revocado = true;
        public void HabilitarMesa(string qr) => _mesas[qr].SesionMesaId = Guid.NewGuid();
        public void CerrarYAbrirNuevaAtencion(string qr) => _mesas[qr].SesionMesaId = Guid.NewGuid();

        public void CambiarCartaCentro(long version, decimal precioLomo, bool ajiDisponible)
            => _cartas[SucursalCentro] = (version, [
                new ProductoDto(ProdLomo, CatPlatos, "Lomo saltado", "Clásico", null, precioLomo, true, true),
                new ProductoDto(ProdAji, CatPlatos, "Ají de gallina", "Con arroz", null, 20.00m, ajiDisponible, true),
            ]);

        public void DecidirPedido(Guid id, bool aceptar, string? motivo)
        {
            var p = _pedidos.Single(x => x.Id == id);
            p.Estado = aceptar ? "Aceptado" : "Rechazado";
            p.MotivoRechazo = aceptar ? null : motivo;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var ruta = request.RequestUri!.AbsolutePath;
            _rutas.Add(ruta);

            if (request.Method == HttpMethod.Post && ruta == "/api/v1/public/mesa/validar")
                return await ManejarValidarOCartaAsync(request, incluirCarta: false, ct);
            if (request.Method == HttpMethod.Post && ruta == "/api/v1/public/carta/mesa")
                return await ManejarValidarOCartaAsync(request, incluirCarta: true, ct);
            if (request.Method == HttpMethod.Post && ruta == "/api/v1/public/mesa/sesion")
                return await ManejarSesionAsync(request, ct);
            if (request.Method == HttpMethod.Post && ruta == "/api/v1/public/pedidos")
                return await ManejarRegistrarPedidoAsync(request, ct);
            if (request.Method == HttpMethod.Get && ruta == "/api/v1/public/pedidos")
                return ManejarListarPedidos(request);
            if (request.Method == HttpMethod.Get && ruta.StartsWith("/api/v1/public/pedidos/", StringComparison.Ordinal))
                return ManejarConsultarPedido(request, ruta);

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private async Task<HttpResponseMessage> ManejarValidarOCartaAsync(HttpRequestMessage req, bool incluirCarta, CancellationToken ct)
        {
            var cuerpo = await req.Content!.ReadFromJsonAsync<QrBody>(JsonWeb, ct);
            if (!EsHex64(cuerpo?.Token))
                return JsonResp(HttpStatusCode.BadRequest, new { codigo = "qr_invalido" });
            if (!_mesas.TryGetValue(cuerpo!.Token!, out var m))
                return JsonResp(HttpStatusCode.NotFound, new { codigo = "qr_invalido" });
            if (m.Revocado)
                return JsonResp(HttpStatusCode.Gone, new { codigo = "qr_revocado" });

            if (!incluirCarta)
            {
                return JsonResp(HttpStatusCode.OK, new
                {
                    token = cuerpo.Token,
                    sucursalId = m.Config.SucursalId,
                    sede = m.Config.Sede,
                    mesaId = m.Config.MesaId,
                    salonId = m.Config.SucursalId == SucursalCentro ? SalonCentro : Guid.Empty,
                    salon = m.Config.Salon,
                    numero = m.Config.Numero,
                    venceUtc = DateTimeOffset.UtcNow.AddHours(2),
                });
            }

            var (version, productos) = _cartas[m.Config.SucursalId];
            return JsonResp(HttpStatusCode.OK, new
            {
                sucursalId = m.Config.SucursalId,
                version,
                moneda = m.Config.Moneda,
                restauranteDisponible = true,
                categorias = new[] { new { id = CatPlatos, nombre = "Platos" } },
                productos = productos.Select(p => new
                {
                    p.Id, p.CategoriaId, p.Nombre, p.Descripcion, p.ImagenUrl, p.Precio, p.Disponible, p.Publicado,
                }),
            });
        }

        private async Task<HttpResponseMessage> ManejarSesionAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var cuerpo = await req.Content!.ReadFromJsonAsync<QrBody>(JsonWeb, ct);
            if (!EsHex64(cuerpo?.Token))
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            if (!_mesas.TryGetValue(cuerpo!.Token!, out var m) || m.Revocado || m.SesionMesaId is null)
                return JsonResp(HttpStatusCode.Forbidden, new { codigo = "mesa_no_habilitada" });

            var comensalId = Guid.NewGuid();
            var bearer = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var vence = DateTimeOffset.UtcNow.AddHours(2);
            _sesiones[bearer] = new SesionReg(cuerpo.Token!, m.Config.SucursalId, m.Config.Sede, m.Config.Numero,
                m.Config.Moneda, m.SesionMesaId.Value, comensalId, vence);
            return JsonResp(HttpStatusCode.OK, new
            {
                sesionMesaId = m.SesionMesaId.Value,
                sesionComensalId = comensalId,
                token = bearer,
                venceUtc = vence,
            });
        }

        private async Task<HttpResponseMessage> ManejarRegistrarPedidoAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (EsperaEnRegistrar is not null)
                await EsperaEnRegistrar;

            var claveTexto = req.Headers.TryGetValues("Idempotency-Key", out var vals) ? vals.FirstOrDefault() : null;
            UltimaClaveIdempotencia = claveTexto;
            var bodyStr = await req.Content!.ReadAsStringAsync(ct);
            var p = JsonSerializer.Deserialize<SolicitudPedido>(bodyStr, JsonWeb);
            if (!Guid.TryParseExact(claveTexto, "D", out var clave) || clave == Guid.Empty || p is null || p.MedioPago != "caja" || p.Lineas.Count == 0)
                return JsonResp(HttpStatusCode.UnprocessableEntity, new { codigo = "solicitud_invalida" });

            var sesion = Autorizar(req);
            if (sesion is null || sesion.ComensalId != p.SesionComensalId || sesion.SesionMesaId != p.SesionMesaId)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);

            var huella = SHA256.HashData(Encoding.UTF8.GetBytes(bodyStr));
            if (_idempotencia.TryGetValue((sesion.ComensalId, clave), out var previa))
            {
                if (!huella.SequenceEqual(previa.Huella))
                    return JsonResp(HttpStatusCode.Conflict, new { codigo = "conflicto_idempotencia" });
                return JsonResp(HttpStatusCode.OK, SerializarPedido(_pedidos.Single(x => x.Id == previa.PedidoId)));
            }

            var (version, productos) = _cartas[sesion.SucursalId];
            var porId = productos.ToDictionary(x => x.Id);
            if (version != p.VersionCarta || p.Lineas.Any(l => !porId.TryGetValue(l.ProductoId, out var prod) || !prod.Disponible))
            {
                var cambios = p.Lineas.Select(l =>
                {
                    porId.TryGetValue(l.ProductoId, out var prod);
                    return new { l.ProductoId, nombre = prod?.Nombre ?? "", precioNuevo = prod?.Precio, disponible = prod?.Disponible ?? false };
                });
                return JsonResp(HttpStatusCode.Conflict, new { codigo = "carta_cambiada", versionCarta = version, cambios });
            }

            var lineas = p.Lineas.Select(l =>
            {
                var prod = porId[l.ProductoId];
                return new LineaReg(prod.Id, prod.Nombre, l.Cantidad, prod.Precio, l.Observacion?.Trim() ?? "", prod.Precio * l.Cantidad);
            }).ToList();
            var id = Guid.NewGuid();
            var nuevo = new PedidoReg
            {
                Id = id,
                Numero = "QR-" + id.ToString("N")[..12].ToUpperInvariant(),
                SucursalId = sesion.SucursalId,
                Sede = sesion.Sede,
                MesaNumero = sesion.MesaNumero,
                SesionMesaId = sesion.SesionMesaId,
                ComensalId = sesion.ComensalId,
                CreadoUtc = DateTimeOffset.UtcNow.AddSeconds(++_seq),
                Moneda = sesion.Moneda,
                Total = lineas.Sum(l => l.Subtotal),
                MedioPago = "caja",
                Comentario = p.Comentario,
                Lineas = lineas,
            };
            _pedidos.Add(nuevo);
            _idempotencia[(sesion.ComensalId, clave)] = (huella, id);

            if (Simular503DespuesDeRegistrar)
                return JsonResp(HttpStatusCode.ServiceUnavailable, new { codigo = "central_no_disponible", correlacion = "test-503" });

            var resp = JsonResp(HttpStatusCode.Created, SerializarPedido(nuevo));
            resp.Headers.Location = new Uri($"/api/v1/public/pedidos/{id}", UriKind.Relative);
            return resp;
        }

        private HttpResponseMessage ManejarConsultarPedido(HttpRequestMessage req, string ruta)
        {
            var sesion = Autorizar(req);
            if (sesion is null) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            var id = Guid.Parse(ruta["/api/v1/public/pedidos/".Length..]);
            var p = _pedidos.SingleOrDefault(x => x.Id == id && x.ComensalId == sesion.ComensalId && x.SesionMesaId == sesion.SesionMesaId);
            return p is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : JsonResp(HttpStatusCode.OK, SerializarPedido(p));
        }

        private HttpResponseMessage ManejarListarPedidos(HttpRequestMessage req)
        {
            var sesion = Autorizar(req);
            if (sesion is null) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            var lista = _pedidos
                .Where(x => x.ComensalId == sesion.ComensalId && x.SesionMesaId == sesion.SesionMesaId)
                .OrderByDescending(x => x.CreadoUtc)
                .Select(SerializarPedido)
                .ToList();
            return JsonResp(HttpStatusCode.OK, lista);
        }

        private SesionReg? Autorizar(HttpRequestMessage req)
        {
            var auth = req.Headers.Authorization;
            if (auth is null || !string.Equals(auth.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(auth.Parameter))
                return null;
            if (!_sesiones.TryGetValue(auth.Parameter, out var s))
                return null;
            var mesa = _mesas[s.Qr];
            if (mesa.Revocado || mesa.SesionMesaId != s.SesionMesaId || s.VenceUtc <= DateTimeOffset.UtcNow)
                return null;
            return s;
        }

        private static object SerializarPedido(PedidoReg p) => new
        {
            p.Id, p.Numero, p.SucursalId, p.Sede, p.MesaNumero,
            registradoUtc = p.CreadoUtc, p.Moneda, p.Total, p.MedioPago, p.Estado, p.EstadoPago,
            p.MotivoRechazo, p.Comentario,
            lineas = p.Lineas.Select(l => new { l.ProductoId, l.Nombre, l.Cantidad, l.PrecioUnitario, l.Observacion, l.Subtotal }),
        };

        private static bool EsHex64(string? t)
            => t is { Length: 64 } && t.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

        private static HttpResponseMessage JsonResp(HttpStatusCode status, object payload) => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonWeb), Encoding.UTF8, "application/json"),
        };

        private sealed record QrBody(string? Token);
    }
}
