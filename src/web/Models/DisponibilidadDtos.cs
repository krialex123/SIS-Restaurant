using System.Text.Json.Serialization;

namespace SisRestaurant.Web.Models;

/// <summary>
/// Modalidades de bloqueo de un producto por sede (revisión del PR #32). Las administra el personal autorizado desde el POS o
/// la interfaz de cocina; la web del cliente solo recibe el resultado en la carta (<see cref="ProductoDto.Disponible"/> y
/// <see cref="ProductoDto.Publicado"/>) y NUNCA el motivo interno.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ModalidadBloqueo>))]
public enum ModalidadBloqueo
{
    /// <summary>Agotado durante un tiempo (por ejemplo, 30 minutos). Vuelve solo al vencer.</summary>
    Temporal,

    /// <summary>Agotado hasta el cierre del día operativo.</summary>
    HastaFinDelDia,

    /// <summary>Agotado hasta que el personal lo habilite.</summary>
    HastaHabilitacionManual,

    /// <summary>No se publica: desaparece de la carta del cliente.</summary>
    OcultoEnCarta,
}

/// <summary>
/// SIMULADO: bloqueo vigente de un producto en una sede. <see cref="MotivoInterno"/> es solo para el personal: no viaja al cliente.
/// </summary>
public sealed record BloqueoProducto(
    Guid SucursalId,
    Guid ProductoId,
    ModalidadBloqueo Modalidad,
    DateTimeOffset DesdeUtc,
    DateTimeOffset? HastaUtc,
    string? MotivoInterno);

/// <summary>Textos para el cliente cuando un plato deja de estar disponible. Nunca incluyen el motivo interno del bloqueo.</summary>
public static class TextosDisponibilidad
{
    public const string Titulo = "Este plato ya no está disponible";

    public static string Detalle(string nombre)
        => $"Lo sentimos, {nombre} se ha agotado por hoy. Puedes retirarlo de tu pedido o elegir otro plato de nuestra carta.";

    public static string Etiqueta(ModalidadBloqueo modalidad) => modalidad switch
    {
        ModalidadBloqueo.Temporal => "Bloqueo temporal",
        ModalidadBloqueo.HastaFinDelDia => "Hasta finalizar el día operativo",
        ModalidadBloqueo.HastaHabilitacionManual => "Hasta habilitación manual",
        _ => "Ocultar en la carta",
    };
}

/// <summary>
/// Configuración del cierre del día operativo por sucursal (segunda revisión del PR #32).
/// Permite que cada establecimiento defina su propia hora de cierre, incluyendo locales que operan después de medianoche
/// (p. ej. 02:00, 04:00) o cierran antes de medianoche (p. ej. 23:30). La persistencia definitiva será responsabilidad del backend.
/// </summary>
public sealed class ConfiguracionDiaOperativo
{
    public static readonly TimeSpan ZonaPorDefecto = TimeSpan.FromHours(-5);
    public static readonly TimeSpan CierrePorDefectoBase = TimeSpan.FromHours(4);

    private readonly Dictionary<Guid, TimeSpan> _porSucursal = [];

    public ConfiguracionDiaOperativo(
        TimeSpan? cierrePorDefecto = null,
        TimeSpan? zonaHoraria = null,
        IReadOnlyDictionary<Guid, TimeSpan>? cierrePorSucursal = null)
    {
        ZonaHoraria = zonaHoraria ?? ZonaPorDefecto;
        CierrePorDefecto = NormalizarHora(cierrePorDefecto ?? CierrePorDefectoBase);
        if (cierrePorSucursal is not null)
        {
            foreach (var (sucursalId, hora) in cierrePorSucursal)
            {
                _porSucursal[sucursalId] = NormalizarHora(hora);
            }
        }
    }

    public TimeSpan ZonaHoraria { get; }

    public TimeSpan CierrePorDefecto { get; }

    public IReadOnlyDictionary<Guid, TimeSpan> HorariosPorSucursal => _porSucursal;

    public TimeSpan HoraDeCierre(Guid sucursalId)
        => _porSucursal.TryGetValue(sucursalId, out var hora) ? hora : CierrePorDefecto;

    public void ConfigurarSucursal(Guid sucursalId, TimeSpan horaCierre)
        => _porSucursal[sucursalId] = NormalizarHora(horaCierre);

    /// <summary>Próximo cierre del día operativo de <paramref name="sucursalId"/> a partir de <paramref name="ahoraUtc"/>.</summary>
    public DateTimeOffset ProximoCierreUtc(Guid sucursalId, DateTimeOffset ahoraUtc)
        => CalcularProximoCierreUtc(ahoraUtc, HoraDeCierre(sucursalId), ZonaHoraria);

    /// <summary>Calcula el próximo cierre local (antes o después de medianoche) expresado en UTC.</summary>
    public static DateTimeOffset CalcularProximoCierreUtc(DateTimeOffset ahoraUtc, TimeSpan horaCierreLocal, TimeSpan zonaHoraria)
    {
        var hora = NormalizarHora(horaCierreLocal);
        var local = ahoraUtc.ToOffset(zonaHoraria);
        var cierre = new DateTimeOffset(local.Date, zonaHoraria) + hora;
        if (cierre <= local)
        {
            cierre = cierre.AddDays(1);
        }

        return cierre.ToUniversalTime();
    }

    public static TimeSpan NormalizarHora(TimeSpan hora)
    {
        if (hora < TimeSpan.Zero || hora >= TimeSpan.FromHours(24))
        {
            throw new ArgumentOutOfRangeException(nameof(hora), "La hora de cierre debe estar entre 00:00 y 23:59.");
        }

        return hora;
    }
}
