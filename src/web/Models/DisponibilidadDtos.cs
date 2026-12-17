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
