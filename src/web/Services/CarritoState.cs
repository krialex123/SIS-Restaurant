using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

public enum ResultadoAgregar
{
    Agregado,
    NoDisponible,
    CantidadInvalida,
}

/// <summary>
/// Estado del carrito en el navegador. SIMULACIÓN: no llama a ningún servicio, no crea pedidos ni pagos.
/// El subtotal es referencial; el backend valida precios y total (ver docs/arquitectura).
/// </summary>
public sealed class CarritoState(ISesionAlmacen almacen)
{
    public const int CantidadMaxima = 20;
    public const int ObservacionMaxima = 140;
    public const string ClaveCarrito = "sisweb.carrito";
    public const string ClavePedido = "sisweb.pedido";

    private readonly List<ItemCarrito> _items = [];
    private bool _iniciado;

    public IReadOnlyList<ItemCarrito> Items => _items;

    public string MedioPago { get; private set; } = MediosPago.Caja;

    public PedidoDemo? UltimoPedido { get; private set; }

    public int Unidades => _items.Sum(i => i.Cantidad);

    public decimal Subtotal => _items.Sum(i => i.Subtotal);

    public bool Vacio => _items.Count == 0;

    public bool TieneNoDisponibles => _items.Any(i => !i.Producto.Disponible);

    public bool PuedeConfirmar => !Vacio && !TieneNoDisponibles;

    public event Action? OnChange;

    public async Task InicializarAsync()
    {
        if (_iniciado)
        {
            return;
        }

        _iniciado = true;
        try
        {
            var json = await almacen.LeerAsync(ClaveCarrito);
            if (!string.IsNullOrWhiteSpace(json) && JsonSerializer.Deserialize<CarritoGuardado>(json) is { } guardado)
            {
                foreach (var linea in guardado.Lineas)
                {
                    _items.Add(new ItemCarrito
                    {
                        Producto = linea.Producto,
                        Cantidad = Math.Clamp(linea.Cantidad, 1, CantidadMaxima),
                        Observacion = Normalizar(linea.Observacion),
                    });
                }

                if (MediosPago.EsValido(guardado.MedioPago))
                {
                    MedioPago = guardado.MedioPago;
                }
            }

            var pedido = await almacen.LeerAsync(ClavePedido);
            if (!string.IsNullOrWhiteSpace(pedido))
            {
                UltimoPedido = JsonSerializer.Deserialize<PedidoDemo>(pedido);
            }
        }
        catch (JsonException)
        {
            _items.Clear();
            UltimoPedido = null;
        }

        OnChange?.Invoke();
    }

    public ResultadoAgregar Agregar(ProductoDto producto, int cantidad = 1, string? observacion = null)
    {
        if (!producto.Disponible)
        {
            return ResultadoAgregar.NoDisponible;
        }

        if (cantidad is < 1 or > CantidadMaxima)
        {
            return ResultadoAgregar.CantidadInvalida;
        }

        var nota = Normalizar(observacion);
        var existente = _items.FirstOrDefault(i => i.Producto.Id == producto.Id && i.Observacion == nota);
        if (existente is null)
        {
            _items.Add(new ItemCarrito { Producto = producto, Cantidad = cantidad, Observacion = nota });
        }
        else
        {
            existente.Cantidad = Math.Min(CantidadMaxima, existente.Cantidad + cantidad);
        }

        Notificar();
        return ResultadoAgregar.Agregado;
    }

    public void CambiarCantidad(ItemCarrito item, int cantidad)
    {
        if (!_items.Contains(item))
        {
            return;
        }

        if (cantidad < 1)
        {
            _items.Remove(item);
        }
        else
        {
            item.Cantidad = Math.Min(CantidadMaxima, cantidad);
        }

        Notificar();
    }

    public void Quitar(ItemCarrito item)
    {
        if (_items.Remove(item))
        {
            Notificar();
        }
    }

    public void Vaciar()
    {
        _items.Clear();
        Notificar();
    }

    public void EstablecerMedioPago(string medioPago)
    {
        if (MediosPago.EsValido(medioPago) && medioPago != MedioPago)
        {
            MedioPago = medioPago;
            Notificar();
        }
    }

    /// <summary>
    /// Actualiza precio y disponibilidad con la carta vigente. Un producto que ya no existe queda como no disponible
    /// y bloquea la confirmación hasta que se quite del carrito.
    /// </summary>
    public void Sincronizar(CartaDto carta)
    {
        var cambio = false;
        foreach (var item in _items)
        {
            var vigente = carta.Productos.FirstOrDefault(p => p.Id == item.Producto.Id);
            var nuevo = vigente ?? item.Producto with { Disponible = false };
            if (nuevo != item.Producto)
            {
                item.Producto = nuevo;
                cambio = true;
            }
        }

        if (cambio)
        {
            Notificar();
        }
    }

    /// <summary>Confirmación SIMULADA: arma el resumen local y vacía el carrito. No hay llamadas de red.</summary>
    public PedidoDemo? ConfirmarDemo(int? mesaNumero)
    {
        if (!PuedeConfirmar)
        {
            return null;
        }

        var siguiente = SiguienteNumero();
        UltimoPedido = new PedidoDemo(
            Codigo: $"DEMO-{siguiente:D4}",
            MesaNumero: mesaNumero,
            MedioPago: MedioPago,
            Lineas: _items.Select(i => new LineaPedidoDemo(i.Producto.Nombre, i.Cantidad, i.Producto.Precio, i.Observacion)).ToList(),
            Subtotal: Subtotal);
        _items.Clear();
        Notificar();
        return UltimoPedido;
    }

    public void CerrarConfirmacion()
    {
        UltimoPedido = null;
        Notificar();
    }

    public async Task GuardarAsync()
    {
        var guardado = new CarritoGuardado(
            _items.Select(i => new LineaGuardada(i.Producto, i.Cantidad, i.Observacion)).ToList(),
            MedioPago);
        await almacen.GuardarAsync(ClaveCarrito, JsonSerializer.Serialize(guardado));

        if (UltimoPedido is null)
        {
            await almacen.EliminarAsync(ClavePedido);
        }
        else
        {
            await almacen.GuardarAsync(ClavePedido, JsonSerializer.Serialize(UltimoPedido));
        }
    }

    private int _ultimoNumero;

    private int SiguienteNumero()
    {
        if (_ultimoNumero == 0 && UltimoPedido is { } previo
            && int.TryParse(previo.Codigo.AsSpan("DEMO-".Length), out var n))
        {
            _ultimoNumero = n;
        }

        return ++_ultimoNumero;
    }

    private void Notificar()
    {
        OnChange?.Invoke();
        _ = GuardarAsync();
    }

    private static string? Normalizar(string? observacion)
    {
        var limpia = observacion?.Trim();
        if (string.IsNullOrEmpty(limpia))
        {
            return null;
        }

        return limpia.Length > ObservacionMaxima ? limpia[..ObservacionMaxima] : limpia;
    }

    private sealed record LineaGuardada(ProductoDto Producto, int Cantidad, string? Observacion);

    private sealed record CarritoGuardado(List<LineaGuardada> Lineas, string MedioPago);
}
