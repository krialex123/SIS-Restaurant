using System.Text.Json;
using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>Catálogo que envuelve al simulado y permite cortar la conexión o cerrar el restaurante.</summary>
internal sealed class CatalogoConmutable(ICatalogoService interno) : ICatalogoService
{
    public bool SinConexion { get; set; }

    public bool RestauranteCerrado { get; set; }

    public int LecturasSinCache { get; private set; }

    public bool EsSimulado => true;

    public Task<CartaDto> ObtenerCartaAsync(Guid sucursalId, CancellationToken ct = default) => LeerAsync(sucursalId, false, ct);

    public Task<CartaDto> ObtenerCartaSinCacheAsync(Guid sucursalId, CancellationToken ct = default) => LeerAsync(sucursalId, true, ct);

    private async Task<CartaDto> LeerAsync(Guid sucursalId, bool sinCache, CancellationToken ct)
    {
        if (SinConexion)
        {
            throw new HttpRequestException("Sin conexión (prueba)");
        }

        if (sinCache)
        {
            LecturasSinCache++;
        }

        var carta = await interno.ObtenerCartaSinCacheAsync(sucursalId, ct);
        return RestauranteCerrado ? carta with { RestauranteDisponible = false } : carta;
    }
}

/// <summary>Envuelve al servidor simulado: registra lo enviado y puede simular cortes de red antes de llegar.</summary>
internal sealed class PedidoServiceEspia(PedidoServiceSimulado servidor, ISesionAlmacen almacen) : IPedidoService
{
    public List<(SolicitudPedido Solicitud, string Clave)> Envios { get; } = [];

    public int FallosAntesDeLlegar { get; set; }

    public bool ConsultaSinConexion { get; set; }

    public bool ClaveGuardadaAntesDeEnviar { get; private set; }

    /// <summary>
    /// Retiene el envío antes de llegar al servidor hasta que la prueba complete la tarea (simula latencia de red
    /// determinista para probar clics repetidos; Task.Yield no garantiza que el primer envío siga en curso).
    /// </summary>
    public TaskCompletionSource? Pausa { get; set; }

    public bool EsSimulado => true;

    public async Task<ResultadoEnvioPedido> EnviarAsync(ContextoMesa contexto, SolicitudPedido solicitud, string claveIdempotencia,
        CancellationToken ct = default)
    {
        ClaveGuardadaAntesDeEnviar = (await almacen.LeerAsync(EnvioPedidoState.ClaveEnvioDe(contexto)))?.Contains(claveIdempotencia) == true;
        Envios.Add((solicitud, claveIdempotencia));
        if (Pausa is { } pausa)
        {
            await pausa.Task;
        }

        if (FallosAntesDeLlegar > 0)
        {
            FallosAntesDeLlegar--;
            throw new TaskCanceledException("Tiempo agotado (prueba)");
        }

        return await servidor.EnviarAsync(contexto, solicitud, claveIdempotencia, ct);
    }

    public Task<PedidoDto?> ConsultarAsync(ContextoMesa contexto, Guid sesionComensalId, Guid pedidoId, CancellationToken ct = default)
        => ConsultaSinConexion
            ? Task.FromException<PedidoDto?>(new HttpRequestException("Sin conexión (prueba)"))
            : servidor.ConsultarAsync(contexto, sesionComensalId, pedidoId, ct);

    public Task<IReadOnlyList<PedidoDto>> ListarPropiosAsync(ContextoMesa contexto, Guid sesionComensalId, CancellationToken ct = default)
        => ConsultaSinConexion
            ? Task.FromException<IReadOnlyList<PedidoDto>>(new HttpRequestException("Sin conexión (prueba)"))
            : servidor.ListarPropiosAsync(contexto, sesionComensalId, ct);
}

/// <summary>La app completa en memoria: carta demo real, QR simulado, servidor de pedidos simulado y estado web.</summary>
internal sealed class EscenarioPedidos
{
    public static readonly TimeSpan Paso = TimeSpan.FromSeconds(15);

    public SesionAlmacenMemoria Almacen { get; }
    public RelojFalso Reloj { get; }
    public AjustesCartaDemo Ajustes { get; }
    public CatalogoConmutable Catalogo { get; }
    public MesaServiceSimulado Mesas { get; }
    public PedidoServiceSimulado Servidor { get; }
    public PedidoServiceEspia Pedidos { get; }
    public CarritoState Carrito { get; }
    public MesaState Mesa { get; }
    public RevalidacionCartaState Revalidacion { get; }
    public EnvioPedidoState Envio { get; }
    public CartaDto CartaBase { get; private set; } = default!;
    public ContextoMesa Contexto => Mesa.Contexto!;

    private EscenarioPedidos(SesionAlmacenMemoria? almacen = null, RelojFalso? reloj = null)
    {
        Almacen = almacen ?? new SesionAlmacenMemoria();
        Reloj = reloj ?? new RelojFalso(new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero));
        Ajustes = new AjustesCartaDemo(Almacen);
        Catalogo = new CatalogoConmutable(new CatalogoServiceSimulado(Soporte.Cliente(Soporte.ServidorDemo()), null, Ajustes));
        Mesas = new MesaServiceSimulado(Reloj, almacen: Almacen);
        Servidor = new PedidoServiceSimulado(Almacen, Catalogo, Mesas, Reloj, Paso, Ajustes);
        Pedidos = new PedidoServiceEspia(Servidor, Almacen);
        Carrito = new CarritoState(Almacen);
        Mesa = new MesaState(Almacen, Reloj);
        Revalidacion = new RevalidacionCartaState(Catalogo, Carrito);
        Envio = new EnvioPedidoState(Almacen, Pedidos, Carrito, Mesa, Revalidacion, Reloj);
    }

    /// <summary>Mesa validada, carrito vacío y carta leída (sin consultar la revalidación).</summary>
    public static async Task<EscenarioPedidos> CrearAsync(string token = "demo-m05")
    {
        var e = new EscenarioPedidos();
        await e.Carrito.InicializarAsync();
        await e.Envio.InicializarAsync();
        await e.EscanearAsync(token);
        e.CartaBase = await e.Catalogo.ObtenerCartaAsync(e.Contexto.SucursalId);
        return e;
    }

    /// <summary>Recargar la página: mismas claves de sessionStorage, objetos nuevos.</summary>
    public static async Task<EscenarioPedidos> RecargarAsync(EscenarioPedidos anterior)
    {
        var e = new EscenarioPedidos(anterior.Almacen, anterior.Reloj);
        await e.Mesa.InicializarAsync();
        await e.Carrito.InicializarAsync();
        await e.Envio.InicializarAsync();
        e.CartaBase = anterior.CartaBase;
        return e;
    }

    public async Task EscanearAsync(string token)
    {
        // Como PaginaMesa: se envía la identidad anterior para conservar el comensal si sigue en la misma atención.
        var contexto = (await Mesas.ValidarAsync(token, Mesa.IdentidadPara(token))).Contexto!;
        Carrito.AsignarMesa(contexto.Clave, contexto.SesionComensalId);
        await Mesa.EstablecerAsync(contexto);
    }

    public IReadOnlyList<ProductoDto> Disponibles => CartaBase.Productos.Where(p => p.Disponible && p.Publicado).ToList();

    public ProductoDto Agotado => CartaBase.Productos.First(p => !p.Disponible && p.Publicado);

    /// <summary>Carrito con 2 unidades del primer plato disponible (y 1 del segundo, si se pide).</summary>
    public void Llenar(bool dosProductos = false)
    {
        Carrito.Agregar(Disponibles[0], 2, "Sin cebolla");
        if (dosProductos)
        {
            Carrito.Agregar(Disponibles[1], 1);
        }
    }

    public Task<int> PedidosEnServidorAsync() => Servidor.ContarAsync();
}

/// <summary>Entrega 2: revisión final, envío con Idempotency-Key, envío incierto y recuperación.</summary>
public class EnvioPedidoTests
{
    [Fact]
    public async Task EnvioNormal_RegistraUnPedido_VaciaCarrito_YLoGuardaEnMisPedidos()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar(dosProductos: true);
        var esperado = e.Carrito.Subtotal;

        var r = await e.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
        Assert.Equal(esperado, r.Pedido!.Total);
        Assert.Equal(EstadoPedido.Enviado, r.Pedido.Estado);
        Assert.Equal(EstadoPago.PendienteEnCaja, r.Pedido.EstadoPago);
        Assert.Equal(MediosPago.Caja, r.Pedido.MedioPago);
        Assert.Equal(5, r.Pedido.MesaNumero);
        Assert.True(e.Carrito.Vacio);
        Assert.Null(e.Envio.Pendiente);
        Assert.Equal(1, await e.PedidosEnServidorAsync());
        Assert.Single(e.Envio.PedidosDe(e.Contexto.Clave));
    }

    [Fact]
    public async Task Solicitud_LlevaSesiones_Version_PagoEnCaja_Comentario_YSinPrecios()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        e.Carrito.EstablecerComentario("Traer dos cubiertos");

        await e.Envio.ConfirmarAsync();

        var (solicitud, clave) = Assert.Single(e.Pedidos.Envios);
        Assert.Equal(e.Contexto.SesionMesaId, solicitud.SesionMesaId);
        Assert.Equal(e.Envio.SesionComensalId, solicitud.SesionComensalId);
        Assert.NotEqual(Guid.Empty, solicitud.SesionComensalId);
        Assert.Equal(e.CartaBase.Version, solicitud.VersionCarta);
        Assert.Equal(MediosPago.Caja, solicitud.MedioPago);
        Assert.Equal("Traer dos cubiertos", solicitud.Comentario);
        var linea = Assert.Single(solicitud.Lineas);
        Assert.Equal((e.Disponibles[0].Id, 2, "Sin cebolla"), (linea.ProductoId, linea.Cantidad, linea.Observacion));
        Assert.True(Guid.TryParse(clave, out _));
        Assert.DoesNotContain("precio", JsonSerializer.Serialize(solicitud), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ClaveDeReintento_SeGuardaAntesDeEnviar()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();

        await e.Envio.ConfirmarAsync();

        Assert.True(e.Pedidos.ClaveGuardadaAntesDeEnviar);
        Assert.Null(await e.Almacen.LeerAsync(EnvioPedidoState.ClaveEnvioDe(e.Contexto))); // resuelto: ya no queda pendiente
    }

    [Fact]
    public async Task AntesDeEnviar_RevalidaLaCartaSinCache()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();

        await e.Envio.ConfirmarAsync();

        Assert.True(e.Catalogo.LecturasSinCache >= 1);
    }

    [Fact]
    public async Task EnvioIncierto_ConservaCarritoYClave_YElReintentoNoDuplica()
    {
        var e = await EscenarioPedidos.CrearAsync(MesaServiceSimulado.TokenEnvioIncierto);
        e.Llenar();

        var primero = await e.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.Verificando, primero.Estado);
        Assert.Equal(EnvioPedidoState.MensajeVerificando, primero.Mensaje);
        Assert.NotNull(e.Envio.Pendiente);
        Assert.False(e.Carrito.Vacio);
        Assert.Equal(1, await e.PedidosEnServidorAsync()); // el servidor sí lo registró
        Assert.Equal(MotivoBloqueo.EnvioEnVerificacion, e.Envio.Evaluar());

        var reintento = await e.Envio.ReintentarAsync();

        Assert.Equal(EstadoConfirmacion.Enviado, reintento.Estado);
        Assert.Contains("no se duplicó", reintento.Mensaje);
        Assert.Equal(1, await e.PedidosEnServidorAsync());
        Assert.Equal(e.Pedidos.Envios[0].Clave, e.Pedidos.Envios[1].Clave);
        Assert.Equal(e.Pedidos.Envios[0].Solicitud, e.Pedidos.Envios[1].Solicitud);
        Assert.True(e.Carrito.Vacio);
        Assert.Null(e.Envio.Pendiente);
    }

    [Fact]
    public async Task EnvioIncierto_TrasRecargar_SeRecuperaConLaMismaClave()
    {
        var e = await EscenarioPedidos.CrearAsync(MesaServiceSimulado.TokenEnvioIncierto);
        e.Llenar();
        await e.Envio.ConfirmarAsync();
        var clave = e.Envio.Pendiente!.ClaveIdempotencia;

        var recargado = await EscenarioPedidos.RecargarAsync(e);

        Assert.Equal(clave, recargado.Envio.Pendiente?.ClaveIdempotencia);
        Assert.False(recargado.Carrito.Vacio);
        var r = await recargado.Envio.ReintentarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
        Assert.Equal(1, await recargado.PedidosEnServidorAsync());
        Assert.Single(recargado.Envio.PedidosDe(recargado.Contexto.Clave));
    }

    [Fact]
    public async Task ConEnvioPorVerificar_NoSeIniciaOtro()
    {
        var e = await EscenarioPedidos.CrearAsync(MesaServiceSimulado.TokenEnvioIncierto);
        e.Llenar();
        await e.Envio.ConfirmarAsync();

        var otro = await e.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.Verificando, otro.Estado);
        Assert.Single(e.Pedidos.Envios);
        Assert.Equal(1, await e.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task CorteAntesDeLlegar_ElReintentoRegistraUnaSolaVez()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        e.Pedidos.FallosAntesDeLlegar = 2;

        Assert.Equal(EstadoConfirmacion.Verificando, (await e.Envio.ConfirmarAsync()).Estado);
        Assert.Equal(EstadoConfirmacion.Verificando, (await e.Envio.ReintentarAsync()).Estado);
        Assert.Equal(2, e.Envio.Pendiente!.Intentos);
        Assert.Equal(0, await e.PedidosEnServidorAsync());

        Assert.Equal(EstadoConfirmacion.Enviado, (await e.Envio.ReintentarAsync()).Estado);
        Assert.Equal(1, await e.PedidosEnServidorAsync());
        Assert.Single(e.Pedidos.Envios.Select(x => x.Clave).Distinct());
    }

    [Fact]
    public async Task CarritoEditadoMientrasSeVerifica_NoSeBorraAlResolver()
    {
        var e = await EscenarioPedidos.CrearAsync(MesaServiceSimulado.TokenEnvioIncierto);
        e.Llenar();
        await e.Envio.ConfirmarAsync();
        e.Carrito.Agregar(e.Disponibles[1], 1);

        var r = await e.Envio.ReintentarAsync();

        Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
        Assert.Single(r.Pedido!.Lineas); // se registró lo enviado, no la edición
        Assert.Equal(2, e.Carrito.Items.Count); // la edición se conserva para revisarla
    }

    [Fact]
    public async Task MismaClaveConOtroContenido_EsConflicto()
    {
        var e = await EscenarioPedidos.CrearAsync();
        var p = e.Disponibles[0];
        var s1 = new SolicitudPedido(e.Contexto.SesionMesaId!.Value, e.Contexto.SesionComensalId!.Value, e.CartaBase.Version, MediosPago.Caja, null,
            [new LineaSolicitudPedido(p.Id, 1, null)]);
        var s2 = s1 with { Lineas = [new LineaSolicitudPedido(p.Id, 2, null)] };

        var r1 = await e.Servidor.EnviarAsync(e.Contexto, s1, "clave-1");
        var r1b = await e.Servidor.EnviarAsync(e.Contexto, s1, "clave-1");
        var r2 = await e.Servidor.EnviarAsync(e.Contexto, s2, "clave-1");

        Assert.Equal(EstadoEnvio.Registrado, r1.Estado);
        Assert.True(r1b.Repetido);
        Assert.Equal(r1.Pedido!.Id, r1b.Pedido!.Id);
        Assert.Equal(EstadoEnvio.ConflictoIdempotencia, r2.Estado);
        Assert.Equal(1, await e.PedidosEnServidorAsync());
    }
}

/// <summary>Entrega 2: bloqueos antes de enviar (se conservan las reglas aprobadas en la entrega 1).</summary>
public class BloqueosEnvioTests
{
    [Fact]
    public async Task SinConexionAlRevalidar_NoEnvia_YConservaCarrito()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        await e.Revalidacion.RevalidarAsync(e.Contexto.SucursalId);
        e.Catalogo.SinConexion = true;

        var r = await e.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.Bloqueado, r.Estado);
        Assert.Equal(MotivoBloqueo.SinConexion, r.Motivo);
        Assert.Empty(e.Pedidos.Envios);
        Assert.Equal(2, e.Carrito.Unidades);
    }

    [Fact]
    public async Task RestauranteNoDisponible_NoEnvia()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        e.Catalogo.RestauranteCerrado = true;

        var r = await e.Envio.ConfirmarAsync();

        Assert.Equal(MotivoBloqueo.RestauranteNoDisponible, r.Motivo);
        Assert.Empty(e.Pedidos.Envios);
        Assert.False(e.Carrito.Vacio);
    }

    [Fact]
    public async Task SesionVencida_NoEnvia()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        e.Reloj.Avanzar(TimeSpan.FromHours(3));

        var r = await e.Envio.ConfirmarAsync();

        Assert.Equal(MotivoBloqueo.SesionVencida, r.Motivo);
        Assert.Empty(e.Pedidos.Envios);
    }

    [Fact]
    public async Task ContextoDeLaEntrega1SinSesionDeMesa_PideVolverAEscanear()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        await e.Mesa.EstablecerAsync(e.Contexto with { SesionMesaId = null });

        var r = await e.Envio.ConfirmarAsync();

        Assert.Equal(MotivoBloqueo.SinMesa, r.Motivo);
        Assert.Empty(e.Pedidos.Envios);
    }

    [Fact]
    public async Task CarritoAntiguoPendienteDeValidar_NoSeEnvia()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        await e.EscanearAsync("demo-m03"); // otra mesa: el carrito se vacía; se simula uno antiguo sin dueño
        var recargado = await EscenarioPedidos.RecargarAsync(e);
        recargado.Carrito.Agregar(recargado.Disponibles[0], 1);
        await recargado.Almacen.GuardarAsync(CarritoState.ClaveCarrito,
            (await recargado.Almacen.LeerAsync(CarritoState.ClaveCarrito))!.Replace(recargado.Contexto.Clave, "otra"));
        var conAntiguo = await EscenarioPedidos.RecargarAsync(recargado);

        var r = await conAntiguo.Envio.ConfirmarAsync();

        Assert.Equal(MotivoBloqueo.CarritoPendienteDeValidar, r.Motivo);
        Assert.Empty(conAntiguo.Pedidos.Envios);
    }

    [Fact]
    public async Task ServidorRechazaCantidadObservacionComentarioYPagoEnLinea_SinRecortar()
    {
        var e = await EscenarioPedidos.CrearAsync();
        var p = e.Disponibles[0];
        var sesion = e.Contexto.SesionMesaId!.Value;
        SolicitudPedido Base(int cantidad = 1, string? obs = null, string? comentario = null, string pago = MediosPago.Caja)
            => new(sesion, e.Contexto.SesionComensalId!.Value, e.CartaBase.Version, pago, comentario, [new LineaSolicitudPedido(p.Id, cantidad, obs)]);

        var casos = new[]
        {
            Base(cantidad: 21),
            Base(cantidad: 0),
            Base(obs: new string('a', 141)),
            Base(comentario: new string('b', 141)),
            Base(pago: MediosPago.Online),
            Base() with { Lineas = [] },
        };
        foreach (var caso in casos)
        {
            Assert.Equal(EstadoEnvio.Invalido, (await e.Servidor.EnviarAsync(e.Contexto, caso, Guid.NewGuid().ToString())).Estado);
        }

        Assert.Equal(0, await e.PedidosEnServidorAsync());
        Assert.Equal(EstadoEnvio.Registrado, (await e.Servidor.EnviarAsync(e.Contexto, Base(cantidad: 20, obs: new string('a', 140)), "ok")).Estado);
    }

    [Fact]
    public async Task ServidorRechazaQrRevocadoOSesionDeOtraMesa()
    {
        var e = await EscenarioPedidos.CrearAsync();
        var p = e.Disponibles[0];
        var solicitud = new SolicitudPedido(e.Contexto.SesionMesaId!.Value, e.Contexto.SesionComensalId!.Value, e.CartaBase.Version, MediosPago.Caja, null,
            [new LineaSolicitudPedido(p.Id, 1, null)]);

        var revocado = await e.Servidor.EnviarAsync(e.Contexto with { Token = MesaServiceSimulado.TokenRevocado }, solicitud, "a");
        var otraSesion = await e.Servidor.EnviarAsync(e.Contexto, solicitud with { SesionMesaId = Guid.NewGuid() }, "b");

        Assert.Equal(EstadoEnvio.SesionInvalida, revocado.Estado);
        Assert.Equal(EstadoEnvio.SesionInvalida, otraSesion.Estado);
        Assert.Equal(0, await e.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task ServidorRechazaPlatoAgotado_ComoCartaCambiada()
    {
        var e = await EscenarioPedidos.CrearAsync();
        var solicitud = new SolicitudPedido(e.Contexto.SesionMesaId!.Value, e.Contexto.SesionComensalId!.Value, e.CartaBase.Version, MediosPago.Caja, null,
            [new LineaSolicitudPedido(e.Agotado.Id, 1, null)]);

        var r = await e.Servidor.EnviarAsync(e.Contexto, solicitud, "agotado");

        Assert.Equal(EstadoEnvio.CartaCambiada, r.Estado);
        Assert.False(Assert.Single(r.Cambios!).Disponible);
    }
}

/// <summary>Entrega 2: confirmación de cambios de precio y revalidación de la disponibilidad (caso demo-cambia-precio).</summary>
public class CambioPrecioTests
{
    [Fact]
    public async Task CambiaPrecioYSeAgota_NoRegistra_MuestraAnteriorYNuevo_YPideConfirmar()
    {
        var e = await EscenarioPedidos.CrearAsync(MesaServiceSimulado.TokenCambiaPrecio);
        e.Llenar(dosProductos: true);
        var primero = e.Disponibles[0];
        var segundo = e.Disponibles[1];

        var r = await e.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.CartaCambiada, r.Estado);
        Assert.Equal(0, await e.PedidosEnServidorAsync());
        Assert.Equal(2, e.Carrito.Items.Count); // el carrito se conserva
        var item1 = e.Carrito.Items.Single(i => i.Producto.Id == primero.Id);
        Assert.True(item1.CambioPrecio);
        Assert.Equal(primero.Precio, item1.PrecioAnterior);
        Assert.Equal(primero.Precio + PedidoServiceSimulado.AumentoDemo, item1.Producto.Precio);
        Assert.False(e.Carrito.Items.Single(i => i.Producto.Id == segundo.Id).Producto.Disponible);
        Assert.Equal(MotivoBloqueo.ProductosNoDisponibles, e.Envio.Evaluar());

        e.Carrito.Quitar(e.Carrito.Items.Single(i => i.Producto.Id == segundo.Id));
        Assert.Equal(MotivoBloqueo.CambiosDePrecioSinConfirmar, e.Envio.Evaluar());
        Assert.Equal(EstadoConfirmacion.Bloqueado, (await e.Envio.ConfirmarAsync()).Estado);

        Assert.True(e.Carrito.AceptarCambiosDePrecio());
        Assert.Equal(MotivoBloqueo.Ninguno, e.Envio.Evaluar());
        var final = await e.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.Enviado, final.Estado);
        Assert.Equal((primero.Precio + PedidoServiceSimulado.AumentoDemo) * 2, final.Pedido!.Total);
        Assert.Equal(1, await e.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task CambioDePrecio_SobreviveARecargar()
    {
        var e = await EscenarioPedidos.CrearAsync(MesaServiceSimulado.TokenCambiaPrecio);
        e.Llenar();
        await e.Envio.ConfirmarAsync();

        var recargado = await EscenarioPedidos.RecargarAsync(e);
        await recargado.Revalidacion.RevalidarAsync(recargado.Contexto.SucursalId);

        var item = Assert.Single(recargado.Carrito.Items);
        Assert.True(item.CambioPrecio);
        Assert.Equal(e.Disponibles[0].Precio, item.PrecioAnterior);
        Assert.Equal(MotivoBloqueo.CambiosDePrecioSinConfirmar, recargado.Envio.Evaluar());
    }

    [Fact]
    public async Task Sincronizar_GuardaElPrecioVisto_YLoOlvidaSiVuelve()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        var p = Soporte.Producto(precio: 20m);
        carrito.Agregar(p, 1);

        carrito.Sincronizar(new CartaDto(2, "PEN", true, [], [p with { Precio = 23m }]));
        Assert.Equal(20m, carrito.Items[0].PrecioAnterior);
        Assert.True(carrito.TieneCambiosDePrecio);

        carrito.Sincronizar(new CartaDto(3, "PEN", true, [], [p with { Precio = 25m }]));
        Assert.Equal(20m, carrito.Items[0].PrecioAnterior); // sigue siendo el que la persona vio

        carrito.Sincronizar(new CartaDto(4, "PEN", true, [], [p]));
        Assert.Null(carrito.Items[0].PrecioAnterior);
        Assert.False(carrito.TieneCambiosDePrecio);
    }

    [Fact]
    public async Task ReglasDeLaEntrega1_NoCambian_ConUnCambioDePrecio()
    {
        // ReglasConfirmacion.Evaluar (entrega 1) sigue igual; el cambio de precio lo exige EvaluarEnvio (entrega 2).
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        await e.Revalidacion.RevalidarAsync(e.Contexto.SucursalId);
        e.Carrito.Items[0].PrecioAnterior = e.Carrito.Items[0].Producto.Precio - 1;

        Assert.Equal(MotivoBloqueo.Ninguno, ReglasConfirmacion.Evaluar(e.Carrito, e.Mesa, e.Revalidacion));
        Assert.Equal(MotivoBloqueo.CambiosDePrecioSinConfirmar, e.Envio.Evaluar());
    }

    [Fact]
    public async Task AjustesDeLaDemo_SubenLaVersionYSeConservanAlRecargar()
    {
        var almacen = new SesionAlmacenMemoria();
        var ajustes = new AjustesCartaDemo(almacen);
        var carta = await Soporte.CartaDemoAsync();
        var p = carta.Productos.First(x => x.Disponible);

        await ajustes.RegistrarAsync(Soporte.SedeCentro, [(p.Id, 99m, (bool?)null)]);
        var otra = await new AjustesCartaDemo(almacen).AplicarAsync(Soporte.SedeCentro, carta);

        Assert.Equal(carta.Version + 1, otra.Version);
        Assert.Equal(99m, otra.Productos.First(x => x.Id == p.Id).Precio);
        Assert.Same(carta, await ajustes.AplicarAsync(SedesDemo.Norte.Id, carta)); // otra sede no cambia
    }
}

/// <summary>Entrega 2: seguimiento, rechazo, volver a pedir y pedidos propios.</summary>
public class SeguimientoPedidoTests
{
    [Fact]
    public async Task Estados_AvanzanPorTiempo_YElPagoVaAparte()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        var id = (await e.Envio.ConfirmarAsync()).Pedido!.Id;
        var vistos = new List<(EstadoPedido, EstadoPago, bool)>();

        for (var i = 0; i <= 5; i++)
        {
            if (i == 5)
            {
                // Revisión PR #32: el pago ya no se simula por tiempo; lo registra el POS (aquí, pago individual).
                var cobro = await e.Servidor.RegistrarCobroAsync(new SolicitudCobro(e.Contexto.SucursalId, e.Contexto.MesaId,
                    e.Contexto.SesionMesaId!.Value, ModalidadPago.Individual, [id], e.Contexto.SesionComensalId), "cobro-1");
                Assert.Equal(EstadoCobro.Registrado, cobro.Estado);
            }

            var p = (await e.Envio.ConsultarAsync(id)).Pedido!;
            vistos.Add((p.Estado, p.EstadoPago, p.EsFinal));
            e.Reloj.Avanzar(EscenarioPedidos.Paso);
        }

        Assert.Equal(
            [
                (EstadoPedido.Enviado, EstadoPago.PendienteEnCaja, false),
                (EstadoPedido.Aceptado, EstadoPago.PendienteEnCaja, false),
                (EstadoPedido.EnPreparacion, EstadoPago.PendienteEnCaja, false),
                (EstadoPedido.Listo, EstadoPago.PendienteEnCaja, false),
                (EstadoPedido.Entregado, EstadoPago.PendienteEnCaja, false), // entregado sin cobrar: saldo pendiente
                (EstadoPedido.Entregado, EstadoPago.Pagado, true),
            ],
            vistos);
    }

    [Fact]
    public async Task CajaRechaza_MuestraMotivo_YSePuedeEditarUnaCopiaSinEnviar()
    {
        var e = await EscenarioPedidos.CrearAsync(MesaServiceSimulado.TokenCajaRechaza);
        e.Llenar(dosProductos: true);
        var enviado = (await e.Envio.ConfirmarAsync()).Pedido!;
        e.Reloj.Avanzar(EscenarioPedidos.Paso);

        var rechazado = (await e.Envio.ConsultarAsync(enviado.Id)).Pedido!;
        Assert.Equal(EstadoPedido.Rechazado, rechazado.Estado);
        Assert.Equal(PedidoServiceSimulado.MotivoRechazoDemo, rechazado.MotivoRechazo);
        Assert.True(rechazado.EsFinal);

        var copia = await e.Envio.CopiarAlCarritoAsync(rechazado);

        Assert.NotNull(copia);
        Assert.Equal(2, copia.Agregadas);
        Assert.Empty(copia.Omitidas);
        Assert.Equal(3, e.Carrito.Unidades);
        Assert.Equal("Sin cebolla", e.Carrito.Items[0].Observacion);
        Assert.Equal(1, await e.PedidosEnServidorAsync()); // nunca se envía solo
        Assert.Null(await e.Envio.CopiarAlCarritoAsync(rechazado)); // el carrito ya no está vacío
    }

    [Fact]
    public async Task VolverAPedir_OmiteAgotados_YNoRecortaElMaximo()
    {
        var e = await EscenarioPedidos.CrearAsync();
        var carta = e.CartaBase;
        var p = e.Disponibles[0];
        var lineas = new List<LineaPedidoDto>
        {
            new(p.Id, p.Nombre, 20, p.Precio, null),
            new(e.Agotado.Id, e.Agotado.Nombre, 1, e.Agotado.Precio, null),
            new(Guid.NewGuid(), "Plato retirado", 1, 10m, null),
        };

        var r = e.Carrito.CopiarLineas(lineas, carta);

        Assert.Equal(1, r.Agregadas);
        Assert.Equal(2, r.Omitidas.Count);
        Assert.Equal(20, e.Carrito.Unidades);

        // 19 + 5: se rechaza la línea copiada y se mantienen las 19.
        var otro = await EscenarioPedidos.CrearAsync();
        otro.Carrito.Agregar(p, 19);
        var r2 = otro.Carrito.CopiarLineas([new LineaPedidoDto(p.Id, p.Nombre, 5, p.Precio, null)], carta);
        Assert.Equal(0, r2.Agregadas);
        Assert.Contains("20", Assert.Single(r2.Omitidas));
        Assert.Equal(19, otro.Carrito.Unidades);
    }

    [Fact]
    public async Task SoloSeVenPedidosPropios()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        var id = (await e.Envio.ConfirmarAsync()).Pedido!.Id;

        Assert.Null(await e.Servidor.ConsultarAsync(e.Contexto, Guid.NewGuid(), id)); // otro comensal
        await e.EscanearAsync("norte-m05"); // otra sede, otra mesa 5
        Assert.Equal(EstadoConsulta.NoEncontrado, (await e.Envio.ConsultarAsync(id)).Estado);
        Assert.Empty(e.Envio.PedidosDe(e.Contexto.Clave));

        await e.EscanearAsync("demo-m05");
        Assert.Equal(EstadoConsulta.Encontrado, (await e.Envio.ConsultarAsync(id)).Estado);
    }

    [Fact]
    public async Task ConsultaSinConexion_NoPierdeElPedido()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        var id = (await e.Envio.ConfirmarAsync()).Pedido!.Id;
        e.Pedidos.ConsultaSinConexion = true;

        Assert.Equal(EstadoConsulta.SinConexion, (await e.Envio.ConsultarAsync(id)).Estado);
        Assert.Single(e.Envio.MisPedidos);
    }

    [Fact]
    public async Task MisPedidos_SeRecuperanAlRecargar()
    {
        var e = await EscenarioPedidos.CrearAsync();
        e.Llenar();
        var pedido = (await e.Envio.ConfirmarAsync()).Pedido!;

        var recargado = await EscenarioPedidos.RecargarAsync(e);

        Assert.Equal(pedido.Numero, Assert.Single(recargado.Envio.PedidosDe(recargado.Contexto.Clave)).Numero);
        Assert.Equal(e.Envio.SesionComensalId, recargado.Envio.SesionComensalId);
        Assert.Equal(EstadoConsulta.Encontrado, (await recargado.Envio.ConsultarAsync(pedido.Id)).Estado);
    }

    [Fact]
    public void Seguimiento_CadaDiezSegundos() => Assert.Equal(TimeSpan.FromSeconds(10), EnvioPedidoState.IntervaloSeguimiento);
}

/// <summary>Entrega 2: comentario general, sesiones y casos de prueba del QR.</summary>
public class CarritoEntregaDosTests
{
    [Fact]
    public async Task Comentario_MaximoSinRecortar_SeGuarda_YSeLimpiaAlEnviar()
    {
        var almacen = new SesionAlmacenMemoria();
        var carrito = new CarritoState(almacen);
        await carrito.InicializarAsync();

        Assert.True(carrito.EstablecerComentario("  Traer dos cubiertos  "));
        Assert.False(carrito.EstablecerComentario(new string('x', 141)));
        Assert.Equal("Traer dos cubiertos", carrito.Comentario);
        Assert.True(carrito.EstablecerComentario(new string('x', 140)));

        var recargado = new CarritoState(almacen);
        await recargado.InicializarAsync();
        Assert.Equal(140, recargado.Comentario!.Length);

        recargado.VaciarTrasEnvio();
        Assert.Null(recargado.Comentario);
    }

    [Fact]
    public async Task PrecioAnterior_SeGuardaEnLaSesion()
    {
        var almacen = new SesionAlmacenMemoria();
        var carrito = new CarritoState(almacen);
        await carrito.InicializarAsync();
        var p = Soporte.Producto(precio: 10m);
        carrito.Agregar(p, 1);
        carrito.Sincronizar(new CartaDto(2, "PEN", true, [], [p with { Precio = 12m }]));
        await carrito.GuardarAsync();

        var recargado = new CarritoState(almacen);
        await recargado.InicializarAsync();

        Assert.Equal(10m, recargado.Items[0].PrecioAnterior);
        Assert.Equal(12m, recargado.Items[0].Producto.Precio);
    }

    [Fact]
    public async Task QrSimulado_DaSesionDeMesa_DistintaPorSede()
    {
        var mesas = new MesaServiceSimulado();
        var centro = (await mesas.ValidarAsync("demo-m05")).Contexto!;
        var norte = (await mesas.ValidarAsync("norte-m05")).Contexto!;

        Assert.NotNull(centro.SesionMesaId);
        Assert.NotEqual(centro.SesionMesaId, norte.SesionMesaId);
        Assert.Equal(centro.SesionMesaId, (await mesas.ValidarAsync("demo-m05")).Contexto!.SesionMesaId); // misma atención
    }

    [Fact]
    public async Task CasosDePrueba_DePedidos()
    {
        var mesas = new MesaServiceSimulado();
        foreach (var (token, escenario) in new[]
                 {
                     (MesaServiceSimulado.TokenEnvioIncierto, EscenarioPedidoDemo.EnvioIncierto),
                     (MesaServiceSimulado.TokenCajaRechaza, EscenarioPedidoDemo.CajaRechaza),
                     (MesaServiceSimulado.TokenCambiaPrecio, EscenarioPedidoDemo.CambiaPrecio),
                     ("demo-m05", EscenarioPedidoDemo.Normal),
                 })
        {
            var contexto = (await mesas.ValidarAsync(token)).Contexto!;
            Assert.Equal(escenario, MesaServiceSimulado.EscenarioDe(contexto.MesaId));
            Assert.Contains(MesaServiceSimulado.Accesos, a => a.Token == token);
        }
    }

    [Fact]
    public void ContextoGuardadoPorLaEntrega1_SigueLeyendose_SinSesionDeMesa()
    {
        const string json = """
            {"Token":"demo-m05","SucursalId":"5ede0000-0000-4000-8000-000000000001","Sede":"Sede Centro",
             "MesaId":"0e5a0001-0000-4000-8000-000000000005","Salon":"Salón principal","Numero":5,
             "VenceUtc":"2026-12-15T22:00:00+00:00"}
            """;

        var contexto = JsonSerializer.Deserialize<ContextoMesa>(json)!;

        Assert.True(contexto.EsCompleto);
        Assert.Null(contexto.SesionMesaId);
    }

    [Fact]
    public void EstadosDelPedido_TienenTexto()
    {
        foreach (var estado in Enum.GetValues<EstadoPedido>())
        {
            Assert.False(string.IsNullOrWhiteSpace(TextosPedido.Estado(estado)));
        }

        Assert.Contains("DEMO", TextosPedido.Pago(EstadoPago.Pagado));
        Assert.Contains("caja", TextosPedido.Pago(EstadoPago.PendienteEnCaja));
    }

    [Fact]
    public void PedidoRechazado_NoSeMuestraComoPendienteDeCobro()
    {
        var p = new PedidoDto(Guid.NewGuid(), "DEMO-0001", Soporte.SedeCentro, "Sede Centro", 7, DateTimeOffset.UnixEpoch, "PEN", 22m,
            MediosPago.Caja, EstadoPedido.Rechazado, EstadoPago.PendienteEnCaja, "motivo", null, []);

        Assert.Equal("Sin cobro (pedido rechazado)", TextosPedido.Pago(p));
        Assert.Equal(TextosPedido.Pago(EstadoPago.PendienteEnCaja), TextosPedido.Pago(p with { Estado = EstadoPedido.Enviado }));
    }

    [Fact]
    public void PedidoDto_SeSerializaConEstadosEnTexto()
    {
        var p = new PedidoDto(Guid.NewGuid(), "DEMO-0001", Soporte.SedeCentro, "Sede Centro", 5, DateTimeOffset.UnixEpoch, "PEN", 22m,
            MediosPago.Caja, EstadoPedido.EnPreparacion, EstadoPago.PendienteEnCaja, null, null, []);

        var json = JsonSerializer.Serialize(p);

        Assert.Contains("\"EnPreparacion\"", json);
        Assert.Contains("\"PendienteEnCaja\"", json);
        Assert.Equal(p.Estado, JsonSerializer.Deserialize<PedidoDto>(json)!.Estado);
    }
}
