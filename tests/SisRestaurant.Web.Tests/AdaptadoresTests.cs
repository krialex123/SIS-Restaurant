using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>Selección de adaptadores reales y simulados según la configuración.</summary>
public class AdaptadoresTests
{
    private static ServiceProvider Construir(Dictionary<string, string?> valores, out EstadoIntegracion estado)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(valores).Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new HttpClient { BaseAddress = new Uri("http://localhost:5080/") });
        services.AddScoped<ISesionAlmacen, SesionAlmacenMemoria>();
        estado = AdaptadoresWeb.Agregar(services, config);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void PorDefecto_TodoSimulado()
    {
        using var sp = Construir([], out var estado);
        using var scope = sp.CreateScope();

        Assert.True(estado.TodoSimulado);
        Assert.IsType<CatalogoServiceSimulado>(scope.ServiceProvider.GetRequiredService<ICatalogoService>());
        Assert.IsType<MesaServiceSimulado>(scope.ServiceProvider.GetRequiredService<IMesaService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<MesaState>());
    }

    [Fact]
    public void ModoApi_UsaTodosLosAdaptadoresReales()
    {
        using var sp = Construir(new() { ["Modo"] = "api", ["ApiBaseUrl"] = "http://localhost:5205" }, out var estado);
        using var scope = sp.CreateScope();

        Assert.False(estado.CatalogoSimulado);
        Assert.False(estado.MesaSimulada);
        Assert.False(estado.PedidosSimulados);
        Assert.False(estado.TodoSimulado);
        Assert.True(estado.TodoReal);
        Assert.IsType<CatalogoServiceApi>(scope.ServiceProvider.GetRequiredService<ICatalogoService>());
        Assert.IsType<MesaServiceApi>(scope.ServiceProvider.GetRequiredService<IMesaService>());
        Assert.IsType<PedidoServiceApi>(scope.ServiceProvider.GetRequiredService<IPedidoService>());
        Assert.Same(estado, sp.GetRequiredService<EstadoIntegracion>());
    }

    [Fact]
    public async Task SesionSimuladaMinutos_DefineLaVigencia()
    {
        using var sp = Construir(new() { ["SesionSimuladaMinutos"] = "15" }, out _);
        using var scope = sp.CreateScope();
        var antes = DateTimeOffset.UtcNow;

        var contexto = (await scope.ServiceProvider.GetRequiredService<IMesaService>().ValidarAsync("demo-m01")).Contexto!;

        Assert.InRange(contexto.VenceUtc, antes.AddMinutes(15), DateTimeOffset.UtcNow.AddMinutes(15));
    }
}
