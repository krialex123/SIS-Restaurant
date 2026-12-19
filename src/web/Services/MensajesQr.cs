using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Textos para cada error del QR y de la sesión de atención. Todas las pantallas dicen lo mismo.</summary>
public static class MensajesQr
{
    public static string Icono(EstadoQr estado) => estado switch
    {
        EstadoQr.Revocado => "🚫",
        EstadoQr.Vencido => "⏱️",
        EstadoQr.SinConexion => "📡",
        EstadoQr.MesaNoHabilitada => "🪑",
        _ => "🔍",
    };

    public static string Titulo(EstadoQr estado) => estado switch
    {
        EstadoQr.Revocado => "Este QR ya no está activo",
        EstadoQr.Vencido => "Tu sesión de mesa venció",
        EstadoQr.SinConexion => "No pudimos validar la mesa",
        EstadoQr.MesaNoHabilitada => "Esta mesa todavía no admite pedidos",
        EstadoQr.Valido => "Mesa validada",
        _ => "Código QR no válido",
    };

    public static string Detalle(EstadoQr estado) => estado switch
    {
        EstadoQr.Revocado => "El código de esta mesa fue reemplazado. Escanea el QR que está ahora en la mesa o pide ayuda al personal.",
        EstadoQr.Vencido => "Por seguridad, la sesión de la mesa expiró. Vuelve a escanear el QR para seguir.",
        EstadoQr.SinConexion => "Revisa tu conexión a internet e inténtalo otra vez.",
        EstadoQr.MesaNoHabilitada => "Esta mesa aún no tiene una atención abierta o no está habilitada para pedir. Consulta al personal y vuelve a intentarlo.",
        EstadoQr.Valido => "",
        _ => "No reconocemos este código. Escanéalo de nuevo o pide ayuda al personal.",
    };

    /// <summary>Texto para el cliente cuando el servidor rechaza la sesión enviada. Nunca expone datos internos.</summary>
    public static string Sesion(EstadoSesionMesa estado) => estado switch
    {
        EstadoSesionMesa.QrRevocado => "Este QR ya no está activo. Escanea el QR que está ahora en la mesa o pide ayuda al personal. Tu pedido no se registró.",
        EstadoSesionMesa.Vencida => "Tu sesión de mesa venció. Vuelve a escanear el QR para seguir. Tu pedido no se registró.",
        EstadoSesionMesa.AtencionCerrada => "La atención de esta mesa ya se cerró. Escanea de nuevo el QR para empezar una nueva atención. Tu pedido no se registró.",
        EstadoSesionMesa.MesaNoHabilitada => "Esta mesa está temporalmente bloqueada o no habilitada para pedir. Consulta al personal y vuelve a intentarlo.",
        EstadoSesionMesa.Vigente => "",
        _ => "Tu sesión no corresponde a la atención vigente de esta mesa. Vuelve a escanear el QR. Tu pedido no se registró.",
    };

    /// <summary>Solo un fallo de red o mesa aún no habilitada tiene sentido reintentarlo con el mismo código.</summary>
    public static bool PermiteReintentar(EstadoQr estado) => estado is EstadoQr.SinConexion or EstadoQr.MesaNoHabilitada;

    public const string EnvioBloqueado = "No se puede enviar ningún pedido hasta validar la mesa.";
}
