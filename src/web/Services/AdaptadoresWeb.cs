using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Qué partes usan datos reales y cuáles simulados. La interfaz lo muestra siempre.</summary>
public sealed record EstadoIntegracion(bool CatalogoSimulado, bool MesaSimulada, bool PedidosSimulados = true)
{
    public bool TodoSimulado => CatalogoSimulado && MesaSimulada;
}

/// <summary>
/// Registra los adaptadores reales o simulados según wwwroot/appsettings.json.
/// <list type="bullet">
/// <item>Carta: "Modo": "Api" usa <see cref="CatalogoServiceApi"/> (GET real); cualquier otro valor, el simulado.</item>
/// <item>Mesa/QR: siempre simulado hasta que se acuerde POST /mesa/validar. No hay adaptador real que activar.</item>
/// <item>Disponibilidad (revisión PR #32): con la carta simulada, los bloqueos del POS se simulan con <see cref="BloqueosProductoDemo"/>
/// (que también avisa al instante); con la API real solo queda la consulta periódica de <see cref="MonitorDisponibilidad"/>.</item>
/// <item>Pedidos (entrega 2): siempre simulados (<see cref="PedidoServiceSimulado"/>) hasta que se acuerden
/// POST /pedidos y GET /pedidos/{id}. Los casos de cambio de precio solo se simulan con la carta simulada.</item>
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
        }

        var duracion = int.TryParse(config["SesionSimuladaMinutos"], out var minutos) && minutos > 0
            ? TimeSpan.FromMinutes(minutos)
            : MesaServiceSimulado.DuracionPorDefecto;
        services.AddScoped<IMesaService>(sp => new MesaServiceSimulado(sp.GetRequiredService<TimeProvider>(), duracion,
            sp.GetRequiredService<ISesionAlmacen>()));
        services.AddScoped(sp => new MesaState(
            sp.GetRequiredService<ISesionAlmacen>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<IAlmacenLocal>()));

        var paso = int.TryParse(config["PasoEstadoSimuladoSegundos"], out var segundos) && segundos > 0
            ? TimeSpan.FromSeconds(segundos)
            : PedidoServiceSimulado.PasoPorDefecto;
        services.AddScoped<IPedidoService>(sp => new PedidoServiceSimulado(
            sp.GetRequiredService<ISesionAlmacen>(),
            sp.GetRequiredService<ICatalogoService>(),
            sp.GetRequiredService<IMesaService>(),
            sp.GetRequiredService<TimeProvider>(),
            paso,
            catalogoReal ? null : sp.GetRequiredService<AjustesCartaDemo>()));
        services.AddScoped(sp => new EnvioPedidoState(
            sp.GetRequiredService<ISesionAlmacen>(),
            sp.GetRequiredService<IPedidoService>(),
            sp.GetRequiredService<CarritoState>(),
            sp.GetRequiredService<MesaState>(),
            sp.GetRequiredService<RevalidacionCartaState>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetService<IAlmacenLocal>()));

        // Actualización automática de disponibilidad (revisión PR #32): aviso inmediato si hay canal y consulta periódica de respaldo.
        var intervalo = int.TryParse(config["IntervaloDisponibilidadSegundos"], out var segundosDisponibilidad) && segundosDisponibilidad > 0
            ? TimeSpan.FromSeconds(segundosDisponibilidad)
            : MonitorDisponibilidad.IntervaloPorDefecto;
        services.AddScoped(sp => new MonitorDisponibilidad(
            sp.GetRequiredService<RevalidacionCartaState>(),
            sp.GetRequiredService<CarritoState>(),
            intervalo,
            sp.GetService<INotificadorDisponibilidad>(),
            sp.GetRequiredService<TimeProvider>()));

        var estado = new EstadoIntegracion(CatalogoSimulado: !catalogoReal, MesaSimulada: true, PedidosSimulados: true);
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
