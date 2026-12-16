namespace SisRestaurant.Web.Models;

public static class MediosPago
{
    public const string Caja = "caja";
    public const string Online = "online";

    public static bool EsValido(string? valor) => valor is Caja or Online;

    public static string Etiqueta(string valor) => valor switch
    {
        Online => "Pago en línea (DEMO)",
        _ => "Pago en caja (DEMO)",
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
