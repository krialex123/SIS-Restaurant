using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SisRestaurant.Web.Services;

/// <summary>Qué partes usan datos reales y cuáles simulados. La interfaz lo muestra siempre.</summary>
public sealed record EstadoIntegracion(bool CatalogoSimulado, bool MesaSimulada)
{
    public bool TodoSimulado => CatalogoSimulado && MesaSimulada;
}

/// <summary>
/// Registra los adaptadores reales o simulados según wwwroot/appsettings.json.
/// <list type="bullet">
/// <item>Carta: "Modo": "Api" usa <see cref="CatalogoServiceApi"/> (GET real); cualquier otro valor, el simulado.</item>
/// <item>Mesa/QR: siempre simulado hasta que se acuerde POST /mesa/validar. No hay adaptador real que activar.</item>
/// </list>
/// </summary>
public static class AdaptadoresWeb
{
    public const string ModoApi = "Api";
    public const string ApiPorDefecto = "http://localhost:5205";

    public static EstadoIntegracion Agregar(IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(TimeProvider.System);

        var catalogoReal = string.Equals(config["Modo"], ModoApi, StringComparison.OrdinalIgnoreCase);
        if (catalogoReal)
        {
            var apiBase = new Uri(config["ApiBaseUrl"] ?? ApiPorDefecto);
            services.AddScoped<ICatalogoService>(_ => new CatalogoServiceApi(new HttpClient { BaseAddress = apiBase }));
        }
        else
        {
            _ = int.TryParse(config["LatenciaSimuladaMs"], out var milisegundos);
            var latencia = TimeSpan.FromMilliseconds(Math.Max(0, milisegundos));
            services.AddScoped<ICatalogoService>(sp => new CatalogoServiceSimulado(sp.GetRequiredService<HttpClient>(), latencia));
        }

        var duracion = int.TryParse(config["SesionSimuladaMinutos"], out var minutos) && minutos > 0
            ? TimeSpan.FromMinutes(minutos)
            : MesaServiceSimulado.DuracionPorDefecto;
        services.AddScoped<IMesaService>(sp => new MesaServiceSimulado(sp.GetRequiredService<TimeProvider>(), duracion));
        services.AddScoped(sp => new MesaState(sp.GetRequiredService<ISesionAlmacen>(), sp.GetRequiredService<TimeProvider>()));

        var estado = new EstadoIntegracion(CatalogoSimulado: !catalogoReal, MesaSimulada: true);
        services.AddSingleton(estado);
        return estado;
    }
}
