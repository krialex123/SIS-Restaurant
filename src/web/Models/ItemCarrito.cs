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

    /// <summary>
    /// Precio que la persona vio cuando el de la carta vigente cambió. Null si no hay cambio pendiente de confirmar.
    /// Se limpia con <see cref="Services.CarritoState.AceptarCambiosDePrecio"/>.
    /// </summary>
    public decimal? PrecioAnterior { get; set; }

    /// <summary>El precio cambió desde que la persona lo vio y todavía no aceptó el nuevo.</summary>
    public bool CambioPrecio => PrecioAnterior is { } anterior && anterior != Producto.Precio;

    public string Clave => $"{Producto.Id}|{Observacion}";

    public decimal Subtotal => Producto.Precio * Cantidad;
}
