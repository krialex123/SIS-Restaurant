
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SisRestaurant.Api.Tests;

public class EndpointsTests
{
    private static WebApplicationFactory<Program> CrearServidor(
        string entorno)
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
                builder.UseEnvironment(entorno));
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/live")]
    [InlineData("/api/v1/public/carta")]
    [InlineData("/api/v1/pos/salones")]
    [InlineData("/api/v1/pos/mesas")]
    [InlineData("/openapi/v1.json")]
    public async Task Endpoints_RespondenCorrectamente(
        string ruta)
    {
        using var servidor = CrearServidor("Development");
        using var cliente = servidor.CreateClient();

        var respuesta = await cliente.GetAsync(ruta);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
    }

    [Fact]
    public async Task Carta_ContieneProductosValidos()
    {
        using var servidor = CrearServidor("Development");
        using var cliente = servidor.CreateClient();

        var contenido = await cliente.GetStringAsync(
            "/api/v1/public/carta");

        using var json = JsonDocument.Parse(contenido);

        var raiz = json.RootElement;

        Assert.Equal("PEN",
            raiz.GetProperty("moneda").GetString());

        var productos = raiz.GetProperty("productos");

        Assert.Equal(3, productos.GetArrayLength());

        foreach (var producto in productos.EnumerateArray())
        {
            Assert.True(
                producto.GetProperty("precio").GetDecimal() > 0);

            Assert.True(
                producto.GetProperty("disponible").GetBoolean());

            Assert.NotEqual(
                Guid.Empty,
                producto.GetProperty("id").GetGuid());
        }
    }

    [Fact]
    public async Task Carta_RespetaRelacionesYTiposDelContratoWeb()
    {
        using var servidor = CrearServidor("Development");
        using var cliente = servidor.CreateClient();
        using var json = JsonDocument.Parse(
            await cliente.GetStringAsync("/api/v1/public/carta"));
        var carta = json.RootElement;
        Assert.True(carta.GetProperty("version").GetInt32() > 0);
        _ = carta.GetProperty("restauranteDisponible").GetBoolean();

        var categorias = new HashSet<Guid>();
        foreach (var categoria in carta.GetProperty("categorias").EnumerateArray())
        {
            var id = categoria.GetProperty("id").GetGuid();
            Assert.NotEqual(Guid.Empty, id);
            Assert.True(categorias.Add(id), "Categoría duplicada");
            Assert.False(string.IsNullOrWhiteSpace(categoria.GetProperty("nombre").GetString()));
        }

        var productos = new HashSet<Guid>();
        foreach (var producto in carta.GetProperty("productos").EnumerateArray())
        {
            Assert.True(productos.Add(producto.GetProperty("id").GetGuid()), "Producto duplicado");
            Assert.Contains(producto.GetProperty("categoriaId").GetGuid(), categorias);
            Assert.False(string.IsNullOrWhiteSpace(producto.GetProperty("nombre").GetString()));
            _ = producto.GetProperty("descripcion").GetString();
            _ = producto.GetProperty("imagenUrl").GetString();
            _ = producto.GetProperty("disponible").GetBoolean();
            var precio = producto.GetProperty("precio").GetDecimal();
            Assert.Equal(decimal.Round(precio, 2), precio);
        }
        Assert.NotEmpty(productos);
    }

    [Fact]
    public async Task Mesas_PertenecenASalonesDelMismoRestaurante()
    {
        using var servidor = CrearServidor("Development");
        using var cliente = servidor.CreateClient();
        using var salones = JsonDocument.Parse(
            await cliente.GetStringAsync("/api/v1/pos/salones"));
        using var mesas = JsonDocument.Parse(
            await cliente.GetStringAsync("/api/v1/pos/mesas"));

        var restaurantesPorSalon = salones.RootElement.EnumerateArray()
            .ToDictionary(s => s.GetProperty("id").GetGuid(),
                          s => s.GetProperty("restauranteId").GetGuid());

        Assert.NotEmpty(mesas.RootElement.EnumerateArray());
        foreach (var mesa in mesas.RootElement.EnumerateArray())
        {
            var salonId = mesa.GetProperty("salonId").GetGuid();
            Assert.True(restaurantesPorSalon.TryGetValue(salonId, out var restauranteId),
                $"No existe el salón {salonId} de la mesa {mesa.GetProperty("id").GetGuid()}.");
            Assert.NotEqual(Guid.Empty, restauranteId);
            Assert.Equal(restauranteId, mesa.GetProperty("restauranteId").GetGuid());
        }
    }

    [Fact]
    public async Task Mesas_ContieneIdentificadoresUnicos()
    {
        using var servidor = CrearServidor("Development");
        using var cliente = servidor.CreateClient();

        var contenido = await cliente.GetStringAsync(
            "/api/v1/pos/mesas");

        using var json = JsonDocument.Parse(contenido);

        var mesas = json.RootElement.EnumerateArray().ToArray();

        Assert.Equal(5, mesas.Length);

        var identificadores = mesas
            .Select(mesa => mesa.GetProperty("id").GetGuid())
            .ToArray();

        Assert.Equal(
            mesas.Length,
            identificadores.Distinct().Count());

        foreach (var mesa in mesas)
        {
            var id = mesa.GetProperty("id").GetGuid();

            Assert.NotEqual(
                mesa.GetProperty("restauranteId").GetGuid(), id);

            Assert.NotEqual(
                mesa.GetProperty("salonId").GetGuid(), id);

            Assert.True(
                mesa.GetProperty("capacidad").GetInt32() > 0);
        }
    }

    [Theory]
    [InlineData("/api/v1/public/carta")]
    [InlineData("/api/v1/pos/salones")]
    [InlineData("/api/v1/pos/mesas")]
    [InlineData("/openapi/v1.json")]
    public async Task EndpointsDemo_NoDisponiblesEnProduccion(
        string ruta)
    {
        using var servidor = CrearServidor("Production");
        using var cliente = servidor.CreateClient();

        var respuesta = await cliente.GetAsync(ruta);

        Assert.Equal(
            HttpStatusCode.NotFound,
            respuesta.StatusCode);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/live")]
    public async Task Monitoreo_DisponibleEnProduccion(
        string ruta)
    {
        using var servidor = CrearServidor("Production");
        using var cliente = servidor.CreateClient();

        var respuesta = await cliente.GetAsync(ruta);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
    }
}
