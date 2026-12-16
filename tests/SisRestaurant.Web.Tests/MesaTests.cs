using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

public class MesaTests
{
    [Theory]
    [InlineData("demo-m01", 1)]
    [InlineData("DEMO-M05", 5)]
    [InlineData("  demo-m03 ", 3)]
    public async Task TokenDemoValido_DevuelveElContextoDeMesa(string token, int numero)
    {
        var contexto = await new MesaServiceSimulado().ValidarAsync(token);

        Assert.NotNull(contexto);
        Assert.Equal(numero, contexto.Numero);
        Assert.True(contexto.SesionActiva);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("xyz")]
    [InlineData("demo-m99")]
    public async Task TokenInvalido_DevuelveNull(string? token)
    {
        Assert.Null(await new MesaServiceSimulado().ValidarAsync(token));
    }

    [Fact]
    public async Task MesaState_ConservaLaMesaEntrePantallasYRecargas()
    {
        var almacen = new SesionAlmacenMemoria();
        var estado = new MesaState(almacen);
        await estado.InicializarAsync();
        Assert.Null(estado.Contexto);

        var contexto = await new MesaServiceSimulado().ValidarAsync("demo-m05");
        await estado.EstablecerAsync(contexto!);

        var recargado = new MesaState(almacen);
        await recargado.InicializarAsync();
        Assert.Equal(contexto, recargado.Contexto);

        await recargado.LimpiarAsync();
        Assert.Null(recargado.Contexto);
    }
}
