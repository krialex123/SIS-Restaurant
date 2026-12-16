using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>Búsqueda por nombre, filtro por categoría y visibilidad (publicado / agotado).</summary>
public class CartaFiltroTests
{
    private static readonly Guid Entradas = Guid.NewGuid();
    private static readonly Guid Fondos = Guid.NewGuid();

    private static readonly CartaDto Carta = new(1, "PEN", true,
        [new CategoriaDto(Entradas, "Entradas"), new CategoriaDto(Fondos, "Fondos"), new CategoriaDto(Guid.NewGuid(), "Vacía")],
        [
            new ProductoDto(Guid.NewGuid(), Entradas, "Causa limeña", null, null, 16.5m, true),
            new ProductoDto(Guid.NewGuid(), Entradas, "Tequeños", null, null, 12m, false),
            new ProductoDto(Guid.NewGuid(), Fondos, "Ají de gallina", null, null, 24m, true),
            new ProductoDto(Guid.NewGuid(), Fondos, "Arroz chaufa", null, null, 22m, true),
            new ProductoDto(Guid.NewGuid(), Fondos, "Pachamanca", null, null, 38m, true, Publicado: false),
        ]);

    private static List<string> Nombres(string? texto, Guid? categoria = null)
        => CartaFiltro.Aplicar(Carta, texto, categoria).Select(p => p.Nombre).ToList();

    [Fact]
    public void SinFiltros_MuestraPublicados_IncluidosAgotados_YOcultaNoPublicados()
    {
        var nombres = Nombres(null);

        Assert.Equal(["Causa limeña", "Tequeños", "Ají de gallina", "Arroz chaufa"], nombres);
        Assert.DoesNotContain("Pachamanca", nombres);
    }

    [Theory]
    [InlineData("causa", "Causa limeña")]
    [InlineData("LIMENA", "Causa limeña")]
    [InlineData("  aji   de ", "Ají de gallina")]
    [InlineData("chaufa", "Arroz chaufa")]
    public void Busqueda_IgnoraMayusculasTildesYEspacios(string texto, string esperado)
    {
        Assert.Equal([esperado], Nombres(texto));
    }

    [Fact]
    public void Busqueda_NoEncuentraPlatosNoPublicados()
    {
        Assert.Empty(Nombres("pachamanca"));
    }

    [Fact]
    public void Busqueda_SinCoincidencias_DevuelveVacio()
    {
        Assert.Empty(Nombres("pizza"));
    }

    [Fact]
    public void CategoriaYBusqueda_SeCombinan()
    {
        Assert.Equal(["Tequeños"], Nombres(null, Entradas).Where(n => n.StartsWith('T')).ToList());
        Assert.Equal(["Arroz chaufa"], Nombres("arroz", Fondos));
        Assert.Empty(Nombres("arroz", Entradas));
    }

    [Fact]
    public void Categorias_SoloLasQueTienenPlatosPublicados()
    {
        Assert.Equal(["Entradas", "Fondos"], CartaFiltro.Categorias(Carta).Select(c => c.Nombre).ToList());
    }

    [Fact]
    public void ProductoSinPublicado_EnElJson_SeConsideraPublicado()
    {
        var producto = System.Text.Json.JsonSerializer.Deserialize<ProductoDto>(
            """{"id":"550e8400-e29b-41d4-a716-446655440011","categoriaId":"550e8400-e29b-41d4-a716-446655440010","nombre":"Lomo","descripcion":null,"imagenUrl":null,"precio":25.0,"disponible":true}""",
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        Assert.NotNull(producto);
        Assert.True(producto.Publicado);
    }

    [Fact]
    public async Task Agotado_NoSePuedeAgregarAlCarrito()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        var agotado = Carta.Productos.Single(p => p.Nombre == "Tequeños");

        Assert.Equal(ResultadoAgregar.NoDisponible, carrito.Agregar(agotado));
        Assert.True(carrito.Vacio);
    }
}
