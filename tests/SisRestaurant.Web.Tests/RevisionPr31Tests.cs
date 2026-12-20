using System.Net;
using System.Text.Json;
using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>Catálogo controlable: sin respuesta configurada simula un fallo de red.</summary>
internal sealed class CatalogoFalso : ICatalogoService
{
    public Func<Guid, Task<CartaDto>>? Responder { get; set; }

    public int Llamadas { get; private set; }

    public bool EsSimulado => true;

    public void Responde(CartaDto carta) => Responder = _ => Task.FromResult(carta);

    public void SinConexion() => Responder = null;

    public Task<CartaDto> ObtenerCartaAsync(Guid sucursalId, CancellationToken ct = default)
    {
        Llamadas++;
        return Responder is { } responder
            ? responder(sucursalId)
            : Task.FromException<CartaDto>(new HttpRequestException("Sin conexión (simulado)"));
    }
}

/// <summary>Carrito, mesa validada y revalidación de la carta, como en la app.</summary>
internal sealed class Escenario
{
    public SesionAlmacenMemoria Almacen { get; } = new();
    public RelojFalso Reloj { get; } = new(new DateTimeOffset(2026, 12, 15, 20, 0, 0, TimeSpan.Zero));
    public CatalogoFalso Catalogo { get; } = new();
    public CarritoState Carrito { get; }
    public MesaState Mesa { get; }
    public RevalidacionCartaState Revalidacion { get; }
    public ContextoMesa Contexto { get; private set; } = default!;
    public ProductoDto Producto { get; } = Soporte.Producto(precio: 16.50m);

    private Escenario(Escenario? anterior = null)
    {
        if (anterior is not null)
        {
            Almacen = anterior.Almacen;
            Reloj = anterior.Reloj;
            Catalogo = anterior.Catalogo;
            Producto = anterior.Producto;
        }

        Carrito = new CarritoState(Almacen);
        Mesa = new MesaState(Almacen, Reloj);
        Revalidacion = new RevalidacionCartaState(Catalogo, Carrito);
    }

    /// <summary>Simula recargar la app con el mismo sessionStorage: carrito y mesa se leen del almacén.</summary>
    public static async Task<Escenario> RecargarAsync(Escenario anterior)
    {
        var e = new Escenario(anterior);
        await e.Mesa.InicializarAsync();
        await e.Carrito.InicializarAsync();
        e.Contexto = e.Mesa.Contexto!;
        return e;
    }

    public static CartaDto Carta(bool restauranteDisponible = true, params ProductoDto[] productos)
        => new(1, "PEN", restauranteDisponible, [], productos);

    /// <summary>Mesa demo-m05 validada y carrito de esa mesa con 2 unidades. La carta todavía no se consultó.</summary>
    public static async Task<Escenario> CrearAsync(string token = "demo-m05", bool conProducto = true)
    {
        var e = new Escenario();
        await e.Carrito.InicializarAsync();
        await e.EscanearAsync(token);
        if (conProducto)
        {
            e.Carrito.Agregar(e.Producto, 2);
        }

        return e;
    }

    public async Task EscanearAsync(string token)
    {
        Contexto = (await new MesaServiceSimulado(Reloj).ValidarAsync(token)).Contexto!;
        Carrito.AsignarMesa(Contexto.Clave);
        await Mesa.EstablecerAsync(Contexto);
    }

    public MotivoBloqueo Motivo => ReglasConfirmacion.Evaluar(Carrito, Mesa, Revalidacion);

    public PedidoDemo? Confirmar() => ReglasConfirmacion.ConfirmarDemo(Carrito, Mesa, Revalidacion);

    public Task<bool> RevalidarAsync() => Revalidacion.RevalidarAsync(Contexto.SucursalId);
}

/// <summary>Punto 1 de la revisión: CartaDto.Version es long (VersionCarta BIGINT).</summary>
public class VersionCartaTests
{
    private const string JsonBigint = """
        {"version": 5000000000, "moneda": "PEN", "restauranteDisponible": true, "categorias": [], "productos": []}
        """;

    [Fact]
    public void Version_EsLong()
        => Assert.Equal(typeof(long), typeof(CartaDto).GetProperty(nameof(CartaDto.Version))!.PropertyType);

    [Fact]
    public void Version_AceptaValoresMayoresQueInt()
    {
        var carta = JsonSerializer.Deserialize<CartaDto>(JsonBigint, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Equal(5_000_000_000L, carta.Version);
    }

    [Fact]
    public async Task AdaptadorApi_LeeVersionBigint()
    {
        var manejador = new ManejadorFalso(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonBigint, System.Text.Encoding.UTF8, "application/json"),
        });

        var carta = await new CatalogoServiceApi(Soporte.Cliente(manejador), _ => "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef").ObtenerCartaAsync(Soporte.SedeCentro);

        Assert.Equal(5_000_000_000L, carta.Version);
    }

    [Fact]
    public async Task CartaDemo_SigueLeyendoseConVersionLong()
        => Assert.Equal(1L, (await Soporte.CartaDemoAsync()).Version);
}

/// <summary>Puntos 2, 3 y 4: restaurante no disponible, fallo de revalidación y reintento.</summary>
public class RevalidacionCartaTests
{
    [Fact]
    public async Task ConCartaVigente_SePuedeConfirmar()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));

        Assert.True(await e.RevalidarAsync());

        Assert.Equal(MotivoBloqueo.Ninguno, e.Motivo);
        Assert.NotNull(e.Confirmar());
    }

    [Fact]
    public async Task RestauranteNoDisponible_BloqueaLaConfirmacion_YConservaElCarrito()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responde(Escenario.Carta(false, e.Producto));
        await e.RevalidarAsync();

        Assert.Equal(MotivoBloqueo.RestauranteNoDisponible, e.Motivo);
        Assert.Null(e.Confirmar());
        Assert.Equal(2, e.Carrito.Unidades);
        Assert.Null(e.Carrito.UltimoPedido);
    }

    [Fact]
    public async Task RestauranteVuelveADisponible_AlReintentar_SeDesbloquea()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responde(Escenario.Carta(false, e.Producto));
        await e.RevalidarAsync();

        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));
        await e.RevalidarAsync();

        Assert.Equal(MotivoBloqueo.Ninguno, e.Motivo);
    }

    [Fact]
    public async Task SinConsultarLaCarta_NoSePuedeConfirmar()
    {
        var e = await Escenario.CrearAsync();

        Assert.Equal(EstadoCarta.SinConsultar, e.Revalidacion.Estado);
        Assert.Equal(MotivoBloqueo.CartaSinRevalidar, e.Motivo);
        Assert.Null(e.Confirmar());
    }

    [Fact]
    public async Task FalloDeConexion_ConservaElCarrito_YBloqueaLaConfirmacion()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.SinConexion();

        Assert.False(await e.RevalidarAsync());

        Assert.Equal(EstadoCarta.SinConexion, e.Revalidacion.Estado);
        Assert.Equal(MotivoBloqueo.SinConexion, e.Motivo);
        Assert.Null(e.Confirmar());
        Assert.Equal(2, e.Carrito.Unidades);
        Assert.Equal(e.Producto, e.Carrito.Items[0].Producto);
    }

    [Fact]
    public async Task FalloDespuesDeUnaCartaVigente_TambienBloquea_PeroConservaLaUltimaCartaParaMostrar()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));
        await e.RevalidarAsync();

        e.Catalogo.SinConexion();
        await e.RevalidarAsync();

        Assert.Equal(MotivoBloqueo.SinConexion, e.Motivo);
        Assert.NotNull(e.Revalidacion.CartaDe(e.Contexto.SucursalId));
        Assert.Equal(2, e.Carrito.Unidades);
    }

    [Fact]
    public async Task TiempoDeEsperaAgotado_SeTrataComoSinConexion()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responder = _ => Task.FromException<CartaDto>(new TaskCanceledException("timeout"));

        Assert.False(await e.RevalidarAsync());
        Assert.Equal(MotivoBloqueo.SinConexion, e.Motivo);
    }

    [Fact]
    public async Task ReintentoExitoso_DesbloqueaYActualizaPrecios()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.SinConexion();
        await e.RevalidarAsync();

        e.Catalogo.Responde(Escenario.Carta(true, e.Producto with { Precio = 18m }));
        Assert.True(await e.RevalidarAsync());

        Assert.Equal(MotivoBloqueo.Ninguno, e.Motivo);
        Assert.Equal(36m, e.Carrito.Subtotal);
        Assert.Equal(2, e.Catalogo.Llamadas);
        Assert.Equal(36m, e.Confirmar()!.Subtotal);
    }

    [Fact]
    public async Task ReintentoExitoso_NoDesbloqueaSiOtraCondicionFalla()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.SinConexion();
        await e.RevalidarAsync();

        e.Catalogo.Responde(Escenario.Carta(true, e.Producto with { Disponible = false }));
        await e.RevalidarAsync();

        Assert.Equal(MotivoBloqueo.ProductosNoDisponibles, e.Motivo);

        e.Catalogo.Responde(Escenario.Carta(false, e.Producto));
        await e.RevalidarAsync();

        Assert.Equal(MotivoBloqueo.RestauranteNoDisponible, e.Motivo);
    }

    [Fact]
    public async Task ReintentoExitoso_ConSesionVencida_SigueBloqueado()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));
        e.Reloj.Avanzar(TimeSpan.FromHours(3));

        await e.RevalidarAsync();

        Assert.Equal(MotivoBloqueo.SesionVencida, e.Motivo);
    }

    [Fact]
    public async Task CartaVigenteDeOtraSede_NoSirveParaConfirmar()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));
        await e.RevalidarAsync();

        await e.EscanearAsync("norte-m05");
        e.Carrito.Agregar(e.Producto, 1);

        Assert.Equal(MotivoBloqueo.CartaSinRevalidar, e.Motivo);
        Assert.Null(e.Revalidacion.CartaDe(e.Contexto.SucursalId));
    }

    [Fact]
    public async Task RespuestaTardiaDeUnaConsultaAnterior_SeIgnora()
    {
        var e = await Escenario.CrearAsync();
        var lenta = new TaskCompletionSource<CartaDto>();
        e.Catalogo.Responder = _ => lenta.Task;
        var primera = e.RevalidarAsync();

        e.Catalogo.Responde(Escenario.Carta(false, e.Producto));
        await e.RevalidarAsync();
        lenta.SetResult(Escenario.Carta(true, e.Producto));

        Assert.False(await primera);
        Assert.Equal(MotivoBloqueo.RestauranteNoDisponible, e.Motivo);
    }
}

/// <summary>Punto 5: el pago en línea sigue deshabilitado mientras no haya pasarela.</summary>
public class PagoOnlineTests
{
    [Fact]
    public void SinPasarela_ElPagoEnLineaNoEstaHabilitado()
    {
        Assert.False(MediosPago.PasarelaOnlineHabilitada);
        Assert.False(MediosPago.EstaHabilitado(MediosPago.Online));
        Assert.True(MediosPago.EstaHabilitado(MediosPago.Caja));
        Assert.False(MediosPago.EstaHabilitado("tarjeta"));
    }

    [Fact]
    public async Task ElegirEnLinea_SeIgnora()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();

        carrito.EstablecerMedioPago(MediosPago.Online);

        Assert.Equal(MediosPago.Caja, carrito.MedioPago);
    }

    [Fact]
    public async Task MedioOnlineGuardado_NoSeRestaura()
    {
        var almacen = new SesionAlmacenMemoria();
        await almacen.GuardarAsync(CarritoState.ClaveCarrito, """{"Lineas":[],"MedioPago":"online","MesaClave":null}""");
        var carrito = new CarritoState(almacen);

        await carrito.InicializarAsync();

        Assert.Equal(MediosPago.Caja, carrito.MedioPago);
    }

    [Fact]
    public async Task LaDemoConfirmaSiempreConPagoEnCaja()
    {
        var e = await Escenario.CrearAsync();
        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));
        await e.RevalidarAsync();
        e.Carrito.EstablecerMedioPago(MediosPago.Online);

        Assert.Equal(MediosPago.Caja, e.Confirmar()!.MedioPago);
    }
}

/// <summary>Punto 6: un carrito antiguo sin mesa no se asigna en silencio a una atención nueva.</summary>
public class CarritoAntiguoTests
{
    /// <summary>Carrito guardado sin mesa (como en la Fase 1) con 3 unidades.</summary>
    private static async Task<Escenario> ConCarritoAntiguoAsync(string token = "demo-m05")
    {
        var e = await Escenario.CrearAsync(token, conProducto: false);
        var almacen = new SesionAlmacenMemoria();
        var antiguo = new CarritoState(almacen);
        await antiguo.InicializarAsync();
        antiguo.Agregar(e.Producto, 3);
        await antiguo.GuardarAsync();
        var json = await almacen.LeerAsync(CarritoState.ClaveCarrito);
        await e.Almacen.GuardarAsync(CarritoState.ClaveCarrito, json!);

        return await Escenario.RecargarAsync(e);
    }

    [Fact]
    public async Task CarritoAntiguoConProductos_SeConserva_PeroQuedaPendiente()
    {
        var e = await ConCarritoAntiguoAsync();

        e.Carrito.AsignarMesa(e.Contexto.Clave);

        Assert.Equal(3, e.Carrito.Unidades);
        Assert.Null(e.Carrito.MesaClave);
        Assert.True(e.Carrito.PendienteDeValidar(e.Contexto.Clave));
    }

    [Fact]
    public async Task CarritoPendiente_NoSePuedeConfirmar_AunqueLaCartaEsteVigente()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);
        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));
        await e.RevalidarAsync();

        Assert.Equal(MotivoBloqueo.CarritoPendienteDeValidar, e.Motivo);
        Assert.Null(e.Confirmar());
        // Aunque alguien llame directamente al carrito, tampoco se confirma.
        Assert.Null(e.Carrito.ConfirmarDemo(e.Contexto.Numero));
        Assert.Equal(3, e.Carrito.Unidades);
    }

    [Fact]
    public async Task UsarEnEstaMesa_LoAsocia_YPermiteConfirmar()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);
        e.Catalogo.Responde(Escenario.Carta(true, e.Producto));
        await e.RevalidarAsync();

        Assert.True(e.Carrito.UsarCarritoEnMesa(e.Contexto.Clave));

        Assert.Equal(e.Contexto.Clave, e.Carrito.MesaClave);
        Assert.False(e.Carrito.PendienteDeValidar(e.Contexto.Clave));
        Assert.Equal(MotivoBloqueo.Ninguno, e.Motivo);
        Assert.Equal(3, e.Confirmar()!.Lineas[0].Cantidad);
    }

    [Fact]
    public async Task EmpezarUnoNuevo_DescartaElAntiguo_YQuedaDeLaMesa()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);

        Assert.True(e.Carrito.EmpezarCarritoNuevo(e.Contexto.Clave));

        Assert.True(e.Carrito.Vacio);
        Assert.Equal(e.Contexto.Clave, e.Carrito.MesaClave);
        Assert.False(e.Carrito.PendienteDeValidar(e.Contexto.Clave));
    }

    [Fact]
    public async Task SinPendiente_UsarOEmpezar_NoHacenNada()
    {
        var e = await Escenario.CrearAsync();

        Assert.False(e.Carrito.UsarCarritoEnMesa(e.Contexto.Clave));
        Assert.False(e.Carrito.EmpezarCarritoNuevo(e.Contexto.Clave));
        Assert.Equal(2, e.Carrito.Unidades);
    }

    [Fact]
    public async Task CarritoAntiguoVacio_SeAsociaDirectamente()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        var clave = (await new MesaServiceSimulado().ValidarAsync("demo-m02")).Contexto!.Clave;

        Assert.False(carrito.AsignarMesa(clave));

        Assert.Equal(clave, carrito.MesaClave);
        Assert.False(carrito.PendienteDeValidar(clave));
    }

    [Fact]
    public async Task ElPendiente_SobreviveARecargar()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);
        await e.Carrito.GuardarAsync();

        var recargado = await Escenario.RecargarAsync(e);
        // MainLayout vuelve a asignar la mesa al recargar: no debe adoptarlo.
        recargado.Carrito.AsignarMesa(recargado.Contexto.Clave);

        Assert.True(recargado.Carrito.PendienteDeValidar(recargado.Contexto.Clave));
        Assert.Equal(3, recargado.Carrito.Unidades);
    }

    [Fact]
    public async Task VaciarElPendiente_YAgregar_QuedaDeLaMesaSinPedirValidacion()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);

        e.Carrito.Vaciar();
        e.Carrito.Agregar(e.Producto, 1);

        Assert.Equal(e.Contexto.Clave, e.Carrito.MesaClave);
        Assert.False(e.Carrito.PendienteDeValidar(e.Contexto.Clave));
    }

    [Fact]
    public async Task PendienteYEscanearOtraMesa_SigueConservadoYPendiente()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);

        await e.EscanearAsync("norte-m02");

        Assert.Equal(3, e.Carrito.Unidades);
        Assert.True(e.Carrito.PendienteDeValidar(e.Contexto.Clave));
    }

    [Fact]
    public async Task UnaVezValidado_ReescanearLaMismaMesaLoConserva_YOtraMesaLoVacia()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);
        e.Carrito.UsarCarritoEnMesa(e.Contexto.Clave);

        await e.EscanearAsync("demo-m05");
        Assert.Equal(3, e.Carrito.Unidades);
        Assert.False(e.Carrito.PendienteDeValidar(e.Contexto.Clave));

        await e.EscanearAsync("demo-m01");
        Assert.True(e.Carrito.Vacio);
    }

    [Fact]
    public async Task ElMaximoDe20PorLinea_SeMantieneAlUsarElCarritoAntiguo()
    {
        var e = await ConCarritoAntiguoAsync();
        e.Carrito.AsignarMesa(e.Contexto.Clave);
        e.Carrito.UsarCarritoEnMesa(e.Contexto.Clave);

        Assert.Equal(ResultadoAgregar.CantidadMaximaSuperada, e.Carrito.Agregar(e.Producto, 18));
        Assert.Equal(ResultadoAgregar.Agregado, e.Carrito.Agregar(e.Producto, 17));
        Assert.Equal(CarritoState.CantidadMaxima, e.Carrito.Unidades);
    }
}
