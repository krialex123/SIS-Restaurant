using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>El carrito pertenece a una mesa de una sede: cambiar de local o de mesa empieza uno nuevo.</summary>
public class SesionCarritoTests
{
    private static async Task<string> ClaveAsync(string token)
        => (await new MesaServiceSimulado().ValidarAsync(token)).Contexto!.Clave;

    [Fact]
    public async Task CambiarDeSede_VaciaElCarrito()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        Assert.False(carrito.AsignarMesa(await ClaveAsync("demo-m05")));
        carrito.Agregar(Soporte.Producto(), 2);

        var vaciado = carrito.AsignarMesa(await ClaveAsync("norte-m05"));

        Assert.True(vaciado);
        Assert.True(carrito.Vacio);
    }

    [Fact]
    public async Task CambiarDeMesa_EnLaMismaSede_VaciaElCarritoYLaConfirmacion()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        carrito.AsignarMesa(await ClaveAsync("demo-m01"));
        carrito.Agregar(Soporte.Producto(), 1);
        Assert.NotNull(carrito.ConfirmarDemo(1));
        carrito.Agregar(Soporte.Producto(), 1);

        Assert.True(carrito.AsignarMesa(await ClaveAsync("demo-m02")));
        Assert.True(carrito.Vacio);
        Assert.Null(carrito.UltimoPedido);
    }

    [Fact]
    public async Task VolverAEscanearLaMismaMesa_ConservaElCarrito()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        var clave = await ClaveAsync("demo-m03");
        carrito.AsignarMesa(clave);
        carrito.Agregar(Soporte.Producto(), 3);

        Assert.False(carrito.AsignarMesa(clave));
        Assert.Equal(3, carrito.Unidades);
    }

    [Fact]
    public async Task LaMesaDelCarrito_SeConservaAlRecargar()
    {
        var almacen = new SesionAlmacenMemoria();
        var carrito = new CarritoState(almacen);
        await carrito.InicializarAsync();
        var clave = await ClaveAsync("norte-m02");
        carrito.AsignarMesa(clave);
        carrito.Agregar(Soporte.Producto(), 1);
        await carrito.GuardarAsync();

        var recargado = new CarritoState(almacen);
        await recargado.InicializarAsync();

        Assert.Equal(clave, recargado.MesaClave);
        Assert.False(recargado.AsignarMesa(clave));
        Assert.Equal(1, recargado.Unidades);
        Assert.True(recargado.AsignarMesa(await ClaveAsync("demo-m02")));
        Assert.True(recargado.Vacio);
    }

    [Fact]
    public async Task CarritoDeLaFase1_SinMesa_SeConservaPeroNoSeAdoptaEnSilencio()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        carrito.Agregar(Soporte.Producto(), 2);
        var clave = await ClaveAsync("demo-m05");

        Assert.False(carrito.AsignarMesa(clave));
        Assert.Equal(2, carrito.Unidades);
        Assert.Null(carrito.MesaClave);
        Assert.True(carrito.PendienteDeValidar(clave));
    }

    [Fact]
    public async Task PlatoQueDejaDePublicarse_QuedaNoDisponibleEnElCarrito()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        var producto = Soporte.Producto();
        carrito.Agregar(producto, 1);

        carrito.Sincronizar(new Models.CartaDto(2, "PEN", true, [], [producto with { Publicado = false }]));

        Assert.True(carrito.TieneNoDisponibles);
        Assert.False(carrito.PuedeConfirmar);
    }
}
