using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

public class CarritoStateTests
{
    private static CarritoState Nuevo() => new(new SesionAlmacenMemoria());

    [Fact]
    public void Agregar_ActualizaUnidadesYSubtotal()
    {
        var carrito = Nuevo();
        var resultado = carrito.Agregar(Soporte.Producto(16.50m), 2);

        Assert.Equal(ResultadoAgregar.Agregado, resultado);
        Assert.Equal(2, carrito.Unidades);
        Assert.Equal(33.00m, carrito.Subtotal);
    }

    [Fact]
    public void Subtotal_UsaDecimalesSinErrorDeRedondeo()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto(0.10m), 3);
        carrito.Agregar(Soporte.Producto(11.50m), 1);

        Assert.Equal(11.80m, carrito.Subtotal);
    }

    [Fact]
    public void Agregar_ProductoNoDisponible_SeRechazaYNoCambiaElCarrito()
    {
        var carrito = Nuevo();
        var resultado = carrito.Agregar(Soporte.Producto(disponible: false));

        Assert.Equal(ResultadoAgregar.NoDisponible, resultado);
        Assert.True(carrito.Vacio);
        Assert.Equal(0m, carrito.Subtotal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Agregar_CantidadMenorQueUno_SeRechaza(int cantidad)
    {
        var carrito = Nuevo();

        Assert.Equal(ResultadoAgregar.CantidadInvalida, carrito.Agregar(Soporte.Producto(), cantidad));
        Assert.True(carrito.Vacio);
    }

    [Fact]
    public void Agregar_CantidadMayorAlMaximoEnLineaNueva_SeRechazaYNoCambiaElCarrito()
    {
        var carrito = Nuevo();

        Assert.Equal(ResultadoAgregar.CantidadMaximaSuperada, carrito.Agregar(Soporte.Producto(), CarritoState.CantidadMaxima + 1));
        Assert.True(carrito.Vacio);
    }

    [Fact]
    public void Agregar_MismoProductoYObservacion_SumaCantidad()
    {
        var carrito = Nuevo();
        var producto = Soporte.Producto();
        Assert.Equal(ResultadoAgregar.Agregado, carrito.Agregar(producto, 15));
        Assert.Equal(ResultadoAgregar.Agregado, carrito.Agregar(producto, 5));

        var item = Assert.Single(carrito.Items);
        Assert.Equal(CarritoState.CantidadMaxima, item.Cantidad);
    }

    [Fact]
    public void Agregar_SuperandoElMaximoEnLineaExistente_SeRechazaSinCambiarLaCantidad()
    {
        var carrito = Nuevo();
        var producto = Soporte.Producto(10m);
        carrito.Agregar(producto, 15);

        var resultado = carrito.Agregar(producto, 10);

        Assert.Equal(ResultadoAgregar.CantidadMaximaSuperada, resultado);
        var item = Assert.Single(carrito.Items);
        Assert.Equal(15, item.Cantidad);
        Assert.Equal(150m, carrito.Subtotal);
    }

    [Fact]
    public void Agregar_UnaUnidadMasCuandoYaEstaEnElMaximo_SeRechaza()
    {
        var carrito = Nuevo();
        var producto = Soporte.Producto();
        carrito.Agregar(producto, CarritoState.CantidadMaxima);

        Assert.Equal(ResultadoAgregar.CantidadMaximaSuperada, carrito.Agregar(producto));
        Assert.Equal(CarritoState.CantidadMaxima, Assert.Single(carrito.Items).Cantidad);
    }

    [Fact]
    public void Agregar_RechazoPorMaximo_NoNotificaCambios()
    {
        var carrito = Nuevo();
        var producto = Soporte.Producto();
        carrito.Agregar(producto, CarritoState.CantidadMaxima);
        var notificaciones = 0;
        carrito.OnChange += () => notificaciones++;

        carrito.Agregar(producto);

        Assert.Equal(0, notificaciones);
    }

    [Fact]
    public void CambiarCantidad_SuperandoElMaximo_SeRechazaYLaLineaQuedaIgual()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto(), 5);
        var item = carrito.Items[0];

        var resultado = carrito.CambiarCantidad(item, CarritoState.CantidadMaxima + 1);

        Assert.Equal(ResultadoCambio.CantidadMaximaSuperada, resultado);
        Assert.Equal(5, item.Cantidad);
    }

    [Fact]
    public void CambiarCantidad_ExactamenteElMaximo_SeAcepta()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto(), 5);
        var item = carrito.Items[0];

        Assert.Equal(ResultadoCambio.Cambiado, carrito.CambiarCantidad(item, CarritoState.CantidadMaxima));
        Assert.Equal(CarritoState.CantidadMaxima, item.Cantidad);
    }

    [Fact]
    public void MensajeCantidadMaxima_IndicaElLimite()
    {
        Assert.Equal("Máximo 20 unidades por producto", CarritoState.MensajeCantidadMaxima);
    }

    [Fact]
    public void Agregar_MismoProductoConOtraObservacion_CreaOtraLinea()
    {
        var carrito = Nuevo();
        var producto = Soporte.Producto();
        carrito.Agregar(producto, 1, "sin cebolla");
        carrito.Agregar(producto, 1, "sin ají");

        Assert.Equal(2, carrito.Items.Count);
    }

    [Fact]
    public void Observacion_SeLimpiaYSeLimitaA140Caracteres()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto(), 1, "  " + new string('x', 200) + "  ");
        carrito.Agregar(Soporte.Producto(), 1, "   ");

        Assert.Equal(CarritoState.ObservacionMaxima, carrito.Items[0].Observacion!.Length);
        Assert.Null(carrito.Items[1].Observacion);
    }

    [Fact]
    public void CambiarCantidad_ActualizaSubtotal_YCeroQuitaLaLinea()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto(10m), 1);
        var item = carrito.Items[0];

        carrito.CambiarCantidad(item, 4);
        Assert.Equal(40m, carrito.Subtotal);

        carrito.CambiarCantidad(item, 0);
        Assert.True(carrito.Vacio);
    }

    [Fact]
    public void Quitar_EliminaLaLinea()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto(), 1);
        carrito.Quitar(carrito.Items[0]);

        Assert.True(carrito.Vacio);
    }

    [Fact]
    public void CarritoVacio_NoSePuedeConfirmar()
    {
        var carrito = Nuevo();

        Assert.False(carrito.PuedeConfirmar);
        Assert.Null(carrito.ConfirmarDemo(5));
        Assert.Null(carrito.UltimoPedido);
    }

    [Fact]
    public void ConfirmarDemo_ArmaResumenMarcadoDemo_YVaciaElCarrito()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto(16.50m, nombre: "Causa"), 2, "sin mayonesa");
        // Sin pasarela habilitada, elegir "en línea" se ignora: la demo confirma con pago en caja.
        carrito.EstablecerMedioPago(MediosPago.Online);

        var pedido = carrito.ConfirmarDemo(5);

        Assert.NotNull(pedido);
        Assert.StartsWith("DEMO-", pedido.Codigo);
        Assert.Equal(5, pedido.MesaNumero);
        Assert.Equal(33.00m, pedido.Subtotal);
        Assert.Equal(MediosPago.Caja, pedido.MedioPago);
        Assert.Contains("DEMO", MediosPago.Etiqueta(pedido.MedioPago));
        Assert.Equal("sin mayonesa", Assert.Single(pedido.Lineas).Observacion);
        Assert.True(carrito.Vacio);
        Assert.Same(pedido, carrito.UltimoPedido);
    }

    [Fact]
    public void ConfirmarDemo_NumeraCorrelativamente()
    {
        var carrito = Nuevo();
        carrito.Agregar(Soporte.Producto());
        var primero = carrito.ConfirmarDemo(1);
        carrito.Agregar(Soporte.Producto());
        var segundo = carrito.ConfirmarDemo(1);

        Assert.Equal("DEMO-0001", primero!.Codigo);
        Assert.Equal("DEMO-0002", segundo!.Codigo);
    }

    [Fact]
    public void EstablecerMedioPago_IgnoraValoresInvalidos()
    {
        var carrito = Nuevo();
        carrito.EstablecerMedioPago("bitcoin");

        Assert.Equal(MediosPago.Caja, carrito.MedioPago);
    }

    [Fact]
    public void Sincronizar_ProductoQueYaNoExiste_BloqueaLaConfirmacion()
    {
        var carrito = Nuevo();
        var producto = Soporte.Producto();
        carrito.Agregar(producto);
        var cartaSinProducto = new CartaDto(2, "PEN", true, [], []);

        carrito.Sincronizar(cartaSinProducto);

        Assert.True(carrito.TieneNoDisponibles);
        Assert.False(carrito.PuedeConfirmar);
        Assert.Null(carrito.ConfirmarDemo(1));

        carrito.Quitar(carrito.Items[0]);
        Assert.False(carrito.TieneNoDisponibles);
    }

    [Fact]
    public void Sincronizar_ActualizaPrecioYDisponibilidadDeLaCarta()
    {
        var carrito = Nuevo();
        var producto = Soporte.Producto(10m);
        carrito.Agregar(producto, 2);
        var carta = new CartaDto(2, "PEN", true, [], [producto with { Precio = 12m, Disponible = false }]);

        carrito.Sincronizar(carta);

        Assert.Equal(24m, carrito.Subtotal);
        Assert.False(carrito.PuedeConfirmar);
    }

    [Fact]
    public async Task Persistencia_RecuperaCarritoYMedioDePagoEnOtraInstancia()
    {
        var almacen = new SesionAlmacenMemoria();
        var carrito = new CarritoState(almacen);
        carrito.Agregar(Soporte.Producto(16.50m, nombre: "Causa"), 3, "sin mayonesa");
        carrito.EstablecerMedioPago(MediosPago.Caja);
        await carrito.GuardarAsync();

        var recargado = new CarritoState(almacen);
        await recargado.InicializarAsync();

        var item = Assert.Single(recargado.Items);
        Assert.Equal("Causa", item.Producto.Nombre);
        Assert.Equal(3, item.Cantidad);
        Assert.Equal("sin mayonesa", item.Observacion);
        Assert.Equal(49.50m, recargado.Subtotal);
        Assert.Equal(MediosPago.Caja, recargado.MedioPago);
    }

    [Fact]
    public async Task Persistencia_RecuperaElUltimoPedidoDemo()
    {
        var almacen = new SesionAlmacenMemoria();
        var carrito = new CarritoState(almacen);
        carrito.Agregar(Soporte.Producto());
        var pedido = carrito.ConfirmarDemo(2);
        await carrito.GuardarAsync();

        var recargado = new CarritoState(almacen);
        await recargado.InicializarAsync();

        Assert.Equal(pedido!.Codigo, recargado.UltimoPedido!.Codigo);
        Assert.True(recargado.Vacio);

        recargado.CerrarConfirmacion();
        await recargado.GuardarAsync();
        Assert.Null(await almacen.LeerAsync(CarritoState.ClavePedido));
    }

    [Fact]
    public async Task Persistencia_CantidadAlteradaFueraDeRango_SeNormalizaAlMaximo()
    {
        var almacen = new SesionAlmacenMemoria();
        var original = new CarritoState(almacen);
        original.Agregar(Soporte.Producto(), CarritoState.CantidadMaxima);
        await original.GuardarAsync();
        var json = (await almacen.LeerAsync(CarritoState.ClaveCarrito))!;
        Assert.Contains("\"Cantidad\":20", json);
        await almacen.GuardarAsync(CarritoState.ClaveCarrito, json.Replace("\"Cantidad\":20", "\"Cantidad\":99"));

        var recargado = new CarritoState(almacen);
        await recargado.InicializarAsync();

        Assert.Equal(CarritoState.CantidadMaxima, Assert.Single(recargado.Items).Cantidad);
    }

    [Fact]
    public async Task Persistencia_JsonCorrupto_ArrancaConCarritoVacio()
    {
        var almacen = new SesionAlmacenMemoria();
        await almacen.GuardarAsync(CarritoState.ClaveCarrito, "{esto no es json");
        var carrito = new CarritoState(almacen);

        await carrito.InicializarAsync();

        Assert.True(carrito.Vacio);
    }
}
