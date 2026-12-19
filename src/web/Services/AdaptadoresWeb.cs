using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Qué partes usan datos reales y cuáles simulados. La interfaz lo muestra siempre.</summary>
public sealed record EstadoIntegracion(bool CatalogoSimulado, bool MesaSimulada, bool PedidosSimulados = true)
{
    public bool TodoSimulado => CatalogoSimulado && MesaSimulada && PedidosSimulados;

    public bool TodoReal => !CatalogoSimulado && !MesaSimulada && !PedidosSimulados;
}

/// <summary>
/// Registra los adaptadores reales o simulados según <c>wwwroot/appsettings.json</c>.
/// <list type="bullet">
/// <item><c>"Modo": "Api"</c>: registra <see cref="MesaServiceApi"/>, <see cref="CatalogoServiceApi"/> y <see cref="PedidoServiceApi"/>
/// contra <c>ApiBaseUrl</c> (por defecto <c>http://localhost:5205</c>). Si la API no responde, la interfaz informa del error sin
/// inventar pedidos, estados ni cobros.</item>
/// <item>Cualquier otro valor (por defecto <c>"Simulado"</c>): mantiene la simulación completa en el navegador claramente identificada
/// como DEMO (<see cref="CatalogoServiceSimulado"/>, <see cref="MesaServiceSimulado"/> y <see cref="PedidoServiceSimulado"/>).</item>
/// </list>
/// </summary>
public static class AdaptadoresWeb
{
    public const string ModoApi = "Api";
    public const string ApiPorDefecto = "http://localhost:5205";

    public static EstadoIntegracion Agregar(IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(TimeProvider.System);

        services.AddScoped(sp => new MesaState(
            sp.GetRequiredService<ISesionAlmacen>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<IAlmacenLocal>()));

        var usarApi = string.Equals(config["Modo"], ModoApi, StringComparison.OrdinalIgnoreCase);
        if (usarApi)
        {
            var apiBase = new Uri(config["ApiBaseUrl"] ?? ApiPorDefecto);
            services.AddScoped<IMesaService>(sp => new MesaServiceApi(
                new HttpClient { BaseAddress = apiBase },
                sp.GetRequiredService<TimeProvider>(),
                () => sp.GetRequiredService<MesaState>().Contexto));
            services.AddScoped<ICatalogoService>(sp => new CatalogoServiceApi(
                new HttpClient { BaseAddress = apiBase },
                sucursalId =>
                {
                    var ctx = sp.GetRequiredService<MesaState>().Contexto;
                    return ctx is not null && ctx.SucursalId == sucursalId ? ctx.Token : null;
                },
                sp.GetRequiredService<TimeProvider>()));
            services.AddScoped<IPedidoService>(sp => new PedidoServiceApi(new HttpClient { BaseAddress = apiBase }, sp.GetService<ILogger<PedidoServiceApi>>()));
        }
        else
        {
            _ = int.TryParse(config["LatenciaSimuladaMs"], out var milisegundos);
            var latencia = TimeSpan.FromMilliseconds(Math.Max(0, milisegundos));
            services.AddScoped(sp => new AjustesCartaDemo(sp.GetRequiredService<ISesionAlmacen>()));
            var diaOperativo = LeerDiaOperativo(config);
            services.AddScoped(_ => diaOperativo);
            services.AddScoped(sp => new BloqueosProductoDemo(
                sp.GetRequiredService<ISesionAlmacen>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ConfiguracionDiaOperativo>()));
            services.AddScoped<INotificadorDisponibilidad>(sp => sp.GetRequiredService<BloqueosProductoDemo>());
            services.AddScoped<ICatalogoService>(sp => new CatalogoServiceSimulado(sp.GetRequiredService<HttpClient>(), latencia,
                sp.GetRequiredService<AjustesCartaDemo>(), sp.GetRequiredService<BloqueosProductoDemo>()));

            var duracion = int.TryParse(config["SesionSimuladaMinutos"], out var minutos) && minutos > 0
                ? TimeSpan.FromMinutes(minutos)
                : MesaServiceSimulado.DuracionPorDefecto;
            services.AddScoped<IMesaService>(sp => new MesaServiceSimulado(sp.GetRequiredService<TimeProvider>(), duracion,
                sp.GetRequiredService<ISesionAlmacen>()));

            var paso = int.TryParse(config["PasoEstadoSimuladoSegundos"], out var segundos) && segundos > 0
                ? TimeSpan.FromSeconds(segundos)
                : PedidoServiceSimulado.PasoPorDefecto;
            services.AddScoped<IPedidoService>(sp => new PedidoServiceSimulado(
                sp.GetRequiredService<ISesionAlmacen>(),
                sp.GetRequiredService<ICatalogoService>(),
                sp.GetRequiredService<IMesaService>(),
                sp.GetRequiredService<TimeProvider>(),
                paso,
                sp.GetRequiredService<AjustesCartaDemo>()));
        }

        services.AddScoped(sp => new EnvioPedidoState(
            sp.GetRequiredService<ISesionAlmacen>(),
            sp.GetRequiredService<IPedidoService>(),
            sp.GetRequiredService<CarritoState>(),
            sp.GetRequiredService<MesaState>(),
            sp.GetRequiredService<RevalidacionCartaState>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<IAlmacenLocal>(),
            sp.GetService<IMesaService>()));

        // Actualización automática de disponibilidad: aviso inmediato si hay canal y consulta periódica de respaldo.
        var intervalo = int.TryParse(config["IntervaloDisponibilidadSegundos"], out var segundosDisponibilidad) && segundosDisponibilidad > 0
            ? TimeSpan.FromSeconds(segundosDisponibilidad)
            : MonitorDisponibilidad.IntervaloPorDefecto;
        services.AddScoped(sp => new MonitorDisponibilidad(
            sp.GetRequiredService<RevalidacionCartaState>(),
            sp.GetRequiredService<CarritoState>(),
            intervalo,
            sp.GetService<INotificadorDisponibilidad>(),
            sp.GetRequiredService<TimeProvider>()));

        var estado = new EstadoIntegracion(CatalogoSimulado: !usarApi, MesaSimulada: !usarApi, PedidosSimulados: !usarApi);
        services.AddSingleton(estado);
        return estado;
    }

    /// <summary>Lee la configuración de cierre del día operativo (por defecto y por sucursal) desde appsettings.json.</summary>
    public static ConfiguracionDiaOperativo LeerDiaOperativo(IConfiguration config)
    {
        var seccion = config.GetSection("DiaOperativo");
        var zona = int.TryParse(seccion["ZonaHorariaHoras"], out var horas) && horas is >= -12 and <= 14
            ? TimeSpan.FromHours(horas)
            : ConfiguracionDiaOperativo.ZonaPorDefecto;
        var cierreDefecto = TryLeerHora(seccion["CierrePorDefecto"], out var h)
            ? h
            : ConfiguracionDiaOperativo.CierrePorDefectoBase;

        var porSucursal = new Dictionary<Guid, TimeSpan>();
        foreach (var hijo in seccion.GetSection("CierrePorSucursal").GetChildren())
        {
            if (Guid.TryParse(hijo.Key, out var sucursalId) && TryLeerHora(hijo.Value, out var horaSucursal))
            {
                porSucursal[sucursalId] = horaSucursal;
            }
        }

        return new ConfiguracionDiaOperativo(cierreDefecto, zona, porSucursal);
    }

    private static bool TryLeerHora(string? texto, out TimeSpan hora)
    {
        if (TimeOnly.TryParseExact(texto?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var horaSolo))
        {
            hora = horaSolo.ToTimeSpan();
            return true;
        }

        hora = default;
        return false;
    }
}
