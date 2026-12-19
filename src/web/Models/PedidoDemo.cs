namespace SisRestaurant.Web.Models;

public static class MediosPago
{
    public const string Caja = "caja";
    public const string Online = "online";

    /// <summary>Medio conocido (sirve para mostrar un resumen guardado). No implica que se pueda elegir hoy.</summary>
    public static bool EsValido(string? valor) => valor is Caja or Online;

    /// <summary>
    /// Falso mientras no exista una pasarela de pago en línea habilitada. Hoy no hay ninguna: el pago en línea se
    /// muestra deshabilitado y no se puede elegir ni restaurar desde la sesión.
    /// </summary>
    public static bool PasarelaOnlineHabilitada => false;

    /// <summary>Medio que el usuario puede elegir ahora mismo.</summary>
    public static bool EstaHabilitado(string? valor) => valor switch
    {
        Caja => true,
        Online => PasarelaOnlineHabilitada,
        _ => false,
    };

    public static string Etiqueta(string valor, bool esSimulado = true) => (valor, esSimulado) switch
    {
        (Online, true) => "Pago en línea (DEMO)",
        (Online, false) => "Pago en línea",
        (_, true) => "Pago en caja (DEMO)",
        (_, false) => "Pago en caja",
    };
}

public sealed record LineaPedidoDemo(string Nombre, int Cantidad, decimal PrecioUnitario, string? Observacion)
{
    public decimal Subtotal => PrecioUnitario * Cantidad;
}

/// <summary>
/// Resultado de la confirmación SIMULADA. No se envía a ningún servidor ni se persiste fuera
/// del sessionStorage del navegador.
/// </summary>
public sealed record PedidoDemo(
    string Codigo,
    int? MesaNumero,
    string MedioPago,
    IReadOnlyList<LineaPedidoDemo> Lineas,
    decimal Subtotal);
