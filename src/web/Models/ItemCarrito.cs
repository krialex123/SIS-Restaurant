namespace SisRestaurant.Web.Models;

/// <summary>
/// SUPUESTO (solo cliente): línea del carrito. Los nombres siguen el borrador de pedido
/// (productoId, cantidad, observacion). El subtotal es referencial: el backend calcula el total real.
/// </summary>
public sealed class ItemCarrito
{
    public required ProductoDto Producto { get; set; }

    public int Cantidad { get; set; } = 1;

    public string? Observacion { get; set; }

    public string Clave => $"{Producto.Id}|{Observacion}";

    public decimal Subtotal => Producto.Precio * Cantidad;
}
