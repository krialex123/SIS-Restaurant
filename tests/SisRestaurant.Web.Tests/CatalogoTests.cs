using System.Net;
using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

public class CatalogoTests
{
    [Fact]
    public async Task Simulado_LeeElJsonDemoConElFormatoDelContrato()
    {
        var servidor = Soporte.ServidorDemo();
        var servicio = new CatalogoServiceSimulado(Soporte.Cliente(servidor));

        var carta = await servicio.ObtenerCartaAsync(Soporte.SedeCentro);

        Assert.True(servicio.EsSimulado);
        Assert.Equal("PEN", carta.Moneda);
        Assert.True(carta.RestauranteDisponible);
        Assert.NotEmpty(carta.Categorias);
        Assert.NotEmpty(carta.Productos);
        var peticion = Assert.Single(servidor.Peticiones);
        Assert.Equal(HttpMethod.Get, peticion.Method);
        Assert.EndsWith("demo/carta-demo.json", peticion.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Simulado_CacheaLaCarta()
    {
        var servidor = Soporte.ServidorDemo();
        var servicio = new CatalogoServiceSimulado(Soporte.Cliente(servidor));

        await servicio.ObtenerCartaAsync(Soporte.SedeCentro);
        await servicio.ObtenerCartaAsync(Soporte.SedeCentro);

        Assert.Single(servidor.Peticiones);
    }

    [Fact]
    public async Task DatosDemo_SonCoherentes()
    {
        var carta = await Soporte.CartaDemoAsync();
        var categorias = carta.Categorias.Select(c => c.Id).ToHashSet();

        Assert.Equal(carta.Categorias.Count, categorias.Count);
        Assert.Equal(carta.Productos.Count, carta.Productos.Select(p => p.Id).Distinct().Count());
        Assert.All(carta.Productos, p =>
        {
            Assert.NotEqual(Guid.Empty, p.Id);
            Assert.Contains(p.CategoriaId, categorias);
            Assert.True(p.Precio > 0);
            Assert.Equal(p.Precio, decimal.Round(p.Precio, 2));
            Assert.False(string.IsNullOrWhiteSpace(p.Nombre));
        });
        Assert.Contains(carta.Productos, p => !p.Disponible);
        Assert.Contains(carta.Productos, p => p.Disponible);
    }

    [Fact]
    public async Task ObtenerProducto_DevuelveElProductoOnull()
    {
        ICatalogoService servicio = new CatalogoServiceSimulado(Soporte.Cliente(Soporte.ServidorDemo()));
        var carta = await servicio.ObtenerCartaAsync(Soporte.SedeCentro);
        var existente = carta.Productos[0];

        Assert.Equal(existente, await servicio.ObtenerProductoAsync(Soporte.SedeCentro, existente.Id));
        Assert.Null(await servicio.ObtenerProductoAsync(Soporte.SedeCentro, Guid.NewGuid()));
    }

    [Fact]
    public async Task Api_LeeLaCartaConUnGetAlEndpointPublico()
    {
        // Ejemplo tomado de docs/arquitectura/diseno-tecnico-v0.2.md §4 y src/api/Endpoints/DemoEndpoints.cs.
        const string json = """
            {"version":12,"moneda":"PEN","restauranteDisponible":true,
             "categorias":[{"id":"550e8400-e29b-41d4-a716-446655440010","nombre":"Platos"}],
             "productos":[{"id":"550e8400-e29b-41d4-a716-446655440011","categoriaId":"550e8400-e29b-41d4-a716-446655440010",
               "nombre":"Lomo saltado","descripcion":"Lomo saltado con arroz","imagenUrl":null,"precio":25.00,"disponible":true}]}
            """;
        var servidor = new ManejadorFalso(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        });
        var servicio = new CatalogoServiceApi(Soporte.Cliente(servidor), _ => "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");

        var carta = await servicio.ObtenerCartaAsync(Soporte.SedeCentro);

        Assert.False(servicio.EsSimulado);
        Assert.Equal(12, carta.Version);
        var producto = Assert.Single(carta.Productos);
        Assert.Equal(25.00m, producto.Precio);
        Assert.Null(producto.ImagenUrl);
        Assert.Equal(Guid.Parse("550e8400-e29b-41d4-a716-446655440010"), producto.CategoriaId);
        var peticion = Assert.Single(servidor.Peticiones);
        Assert.Equal(HttpMethod.Post, peticion.Method);
        Assert.Equal("/" + CatalogoServiceApi.Ruta, peticion.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Api_ConErrorHttp_LanzaExcepcionControlable()
    {
        var servidor = new ManejadorFalso(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var servicio = new CatalogoServiceApi(Soporte.Cliente(servidor), _ => "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");

        await Assert.ThrowsAsync<HttpRequestException>(() => servicio.ObtenerCartaAsync(Soporte.SedeCentro));
    }

    [Fact]
    public async Task Confirmacion_NoHaceNingunaLlamadaDeRed()
    {
        // CarritoState no recibe HttpClient: la confirmación es solo local. Se verifica además que
        // solo se haya hecho la lectura de la carta (GET) durante todo el flujo.
        var servidor = Soporte.ServidorDemo();
        var servicio = new CatalogoServiceSimulado(Soporte.Cliente(servidor));
        var carta = await servicio.ObtenerCartaAsync(Soporte.SedeCentro);
        var carrito = new CarritoState(new SesionAlmacenMemoria());

        carrito.Agregar(carta.Productos.First(p => p.Disponible), 2);
        var pedido = carrito.ConfirmarDemo(3);

        Assert.NotNull(pedido);
        Assert.All(servidor.Peticiones, p => Assert.Equal(HttpMethod.Get, p.Method));
        Assert.Single(servidor.Peticiones);
    }
}
