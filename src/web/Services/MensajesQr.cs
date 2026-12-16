using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Textos para cada error del QR. Todas las pantallas dicen lo mismo.</summary>
public static class MensajesQr
{
    public static string Icono(EstadoQr estado) => estado switch
    {
        EstadoQr.Revocado => "🚫",
        EstadoQr.Vencido => "⏱️",
        EstadoQr.SinConexion => "📡",
        _ => "🔍",
    };

    public static string Titulo(EstadoQr estado) => estado switch
    {
        EstadoQr.Revocado => "Este QR ya no está activo",
        EstadoQr.Vencido => "Tu sesión de mesa venció",
        EstadoQr.SinConexion => "No pudimos validar la mesa",
        EstadoQr.Valido => "Mesa validada",
        _ => "Código QR no válido",
    };

    public static string Detalle(EstadoQr estado) => estado switch
    {
        EstadoQr.Revocado => "El código de esta mesa fue reemplazado. Escanea el QR que está ahora en la mesa o pide ayuda al personal.",
        EstadoQr.Vencido => "Por seguridad, la sesión de la mesa expiró. Vuelve a escanear el QR para seguir.",
        EstadoQr.SinConexion => "Revisa tu conexión a internet e inténtalo otra vez.",
        EstadoQr.Valido => "",
        _ => "No reconocemos este código. Escanéalo de nuevo o pide ayuda al personal.",
    };

    /// <summary>Solo un fallo de red tiene sentido reintentarlo con el mismo código.</summary>
    public static bool PermiteReintentar(EstadoQr estado) => estado == EstadoQr.SinConexion;

    public const string EnvioBloqueado = "No se puede enviar ningún pedido hasta validar la mesa.";
}
