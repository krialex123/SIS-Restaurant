using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>Carta por sede (simulada): precios, disponibilidad y publicación propios de cada local.</summary>
public class SedeCartaTests
{
    private static ProductoDto Buscar(CartaDto carta, string nombre) => carta.Productos.Single(p => p.Nombre == nombre);

    [Fact]
    public async Task MismoPlato_TienePrecioDistintoPorSede()
    {
        var centro = await Soporte.CartaDemoAsync(SedesDemo.Centro);
        var norte = await Soporte.CartaDemoAsync(SedesDemo.Norte);

        Assert.Equal(22m, Buscar(centro, "Arroz chaufa").Precio);
        Assert.Equal(25m, Buscar(norte, "Arroz chaufa").Precio);
    }

    [Fact]
    public async Task AgotadoEnUnaSede_SigueDisponibleEnLaOtra()
    {
        var centro = await Soporte.CartaDemoAsync(SedesDemo.Centro);
        var norte = await Soporte.CartaDemoAsync(SedesDemo.Norte);

        Assert.True(Buscar(centro, "Lomo saltado").Disponible);
        Assert.False(Buscar(norte, "Lomo saltado").Disponible);
        Assert.True(Buscar(norte, "Lomo saltado").Publicado);
    }

    [Fact]
    public async Task CadaSedePideSuPropioArchivo_YSeCacheaPorSede()
    {
        var servidor = Soporte.ServidorDemo();
        var servicio = new CatalogoServiceSimulado(Soporte.Cliente(servidor));

        await servicio.ObtenerCartaAsync(SedesDemo.Centro.Id);
        await servicio.ObtenerCartaAsync(SedesDemo.Norte.Id);
        await servicio.ObtenerCartaAsync(SedesDemo.Centro.Id);

        Assert.Equal(2, servidor.Peticiones.Count);
        Assert.EndsWith(SedesDemo.Centro.ArchivoCarta, servidor.Peticiones[0].RequestUri!.AbsolutePath);
        Assert.EndsWith(SedesDemo.Norte.ArchivoCarta, servidor.Peticiones[1].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task SedeDesconocida_LanzaErrorControlable()
    {
        var servicio = new CatalogoServiceSimulado(Soporte.Cliente(Soporte.ServidorDemo()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => servicio.ObtenerCartaAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ProductoNoPublicado_NoSeObtieneEnEsaSede()
    {
        ICatalogoService servicio = new CatalogoServiceSimulado(Soporte.Cliente(Soporte.ServidorDemo()));
        var centro = await servicio.ObtenerCartaAsync(SedesDemo.Centro.Id);
        var pachamanca = Buscar(centro, "Pachamanca a la olla");

        Assert.False(pachamanca.Publicado);
        Assert.Null(await servicio.ObtenerProductoAsync(SedesDemo.Centro.Id, pachamanca.Id));
        Assert.NotNull(await servicio.ObtenerProductoAsync(SedesDemo.Norte.Id, pachamanca.Id));
    }

    [Fact]
    public async Task CartasDemo_TienenLasMismasCategoriasEIdsCoherentes()
    {
        foreach (var sede in SedesDemo.Todas)
        {
            var carta = await Soporte.CartaDemoAsync(sede);
            var categorias = carta.Categorias.Select(c => c.Id).ToHashSet();

            Assert.Equal("PEN", carta.Moneda);
            Assert.All(carta.Productos, p => Assert.Contains(p.CategoriaId, categorias));
            Assert.Contains(carta.Productos, p => !p.Publicado);
            Assert.Contains(carta.Productos, p => p.Publicado && !p.Disponible);
        }
    }
}
