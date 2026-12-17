using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

public enum ResultadoAgregar
{
    Agregado,
    NoDisponible,
    /// <summary>La cantidad pedida es menor que 1.</summary>
    CantidadInvalida,

    /// <summary>
    /// Agregar esa cantidad dejaría la línea por encima de <see cref="CarritoState.CantidadMaxima"/>.
    /// El carrito no cambia.
    /// </summary>
    CantidadMaximaSuperada,
}

public enum ResultadoCambio
{
    /// <summary>La cantidad se actualizó.</summary>
    Cambiado,

    /// <summary>La cantidad era menor que 1 y la línea se quitó.</summary>
    Quitado,

    /// <summary>La cantidad pedida supera <see cref="CarritoState.CantidadMaxima"/>. La línea no cambia.</summary>
    CantidadMaximaSuperada,

    /// <summary>La línea ya no está en el carrito.</summary>
    NoEncontrado,
}

/// <summary>
/// Estado del carrito en el navegador. SIMULACIÓN: no llama a ningún servicio, no crea pedidos ni pagos.
/// El subtotal es referencial; el backend valida precios y total (ver docs/arquitectura).
/// </summary>
public sealed class CarritoState(ISesionAlmacen almacen)
{
    public const int CantidadMaxima = 20;
    public const int ObservacionMaxima = 140;

    /// <summary>Comentario general del pedido (p. ej. «Traer dos cubiertos»). Mismo límite que la observación.</summary>
    public const int ComentarioMaximo = 140;
    public const string ClaveCarrito = "sisweb.carrito";
    public const string ClavePedido = "sisweb.pedido";

    private readonly List<ItemCarrito> _items = [];
    private bool _iniciado;

    /// <summary>Texto para el usuario cuando se rechaza una cantidad por superar el máximo por línea.</summary>
    public static string MensajeCantidadMaxima => $"Máximo {CantidadMaxima} unidades por producto";

    public IReadOnlyList<ItemCarrito> Items => _items;

    public string MedioPago { get; private set; } = MediosPago.Caja;

    public PedidoDemo? UltimoPedido { get; private set; }

    /// <summary>Comentario general para caja. Null si está vacío.</summary>
    public string? Comentario { get; private set; }

    /// <summary>Líneas cuyo precio cambió desde que la persona lo vio y que todavía no aceptó.</summary>
    public IReadOnlyList<ItemCarrito> CambiosDePrecio => _items.Where(i => i.CambioPrecio).ToList();

    public bool TieneCambiosDePrecio => _items.Any(i => i.CambioPrecio);

    /// <summary>
    /// Mesa dueña del carrito (<see cref="ContextoMesa.Clave"/>: sede + mesa). Null en carritos de la Fase 1 o en un
    /// carrito anterior que el usuario todavía no validó para la mesa actual (ver <see cref="PendienteDeValidar"/>).
    /// </summary>
    public string? MesaClave { get; private set; }

    /// <summary>
    /// Mesa de la atención actual (último QR válido), aunque todavía no sea dueña del carrito. Sirve para asociar
    /// el carrito a esa mesa en cuanto queda vacío: un carrito vacío no tiene nada que validar.
    /// </summary>
    public string? MesaAtencion { get; private set; }

    /// <summary>
    /// Comensal dueño del carrito (<see cref="ContextoMesa.SesionComensalId"/>). Cada celular tiene su propio carrito: si cambia el
    /// comensal dentro de la misma atención, el carrito anterior no se hereda.
    /// </summary>
    public Guid? ComensalId { get; private set; }

    /// <summary>True si la última lectura o escritura del carrito en sessionStorage falló (el carrito sigue en memoria).</summary>
    public bool PersistenciaFallida { get; private set; }

    /// <summary>Líneas cuyo plato ya no está disponible (agotado, bloqueado u oculto).</summary>
    public IReadOnlyList<ItemCarrito> NoDisponibles => _items.Where(i => !i.Producto.Disponible).ToList();

    public int Unidades => _items.Sum(i => i.Cantidad);

    public decimal Subtotal => _items.Sum(i => i.Subtotal);

    public bool Vacio => _items.Count == 0;

    public bool TieneNoDisponibles => _items.Any(i => !i.Producto.Disponible);

    public bool PuedeConfirmar => !Vacio && !TieneNoDisponibles;

    /// <summary>
    /// True si el carrito tiene productos pero no pertenece a la mesa indicada: por ejemplo, un carrito guardado
    /// sin contexto de mesa (Fase 1). No se puede confirmar como si fuera de esa atención hasta que el usuario elija
    /// <see cref="UsarCarritoEnMesa"/> o <see cref="EmpezarCarritoNuevo"/>.
    /// </summary>
    public bool PendienteDeValidar(string clave) => !Vacio && MesaClave != clave;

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
            var (okCarrito, json) = await almacen.IntentarLeerAsync(ClaveCarrito);
            PersistenciaFallida = !okCarrito;
            if (!string.IsNullOrWhiteSpace(json) && JsonSerializer.Deserialize<CarritoGuardado>(json) is { } guardado)
            {
                foreach (var linea in guardado.Lineas)
                {
                    _items.Add(new ItemCarrito
                    {
                        Producto = linea.Producto,
                        // Datos guardados alterados a mano: se normaliza al rango válido (no es una acción del usuario).
                        Cantidad = Math.Clamp(linea.Cantidad, 1, CantidadMaxima),
                        Observacion = Normalizar(linea.Observacion),
                        PrecioAnterior = linea.PrecioAnterior,
                    });
                }

                MesaClave = guardado.MesaClave;
                MesaAtencion = guardado.MesaAtencion;
                ComensalId = guardado.ComensalId;
                Comentario = Normalizar(guardado.Comentario);

                // Un medio guardado que hoy no está habilitado (p. ej. "online" sin pasarela) no se restaura.
                if (MediosPago.EstaHabilitado(guardado.MedioPago))
                {
                    MedioPago = guardado.MedioPago;
                }
            }

            var (_, pedido) = await almacen.IntentarLeerAsync(ClavePedido);
            if (!string.IsNullOrWhiteSpace(pedido))
            {
                UltimoPedido = JsonSerializer.Deserialize<PedidoDemo>(pedido);
            }
        }
        catch (JsonException)
        {
            _items.Clear();
            UltimoPedido = null;
            MesaClave = null;
            MesaAtencion = null;
        }

        OnChange?.Invoke();
    }

    /// <summary>
    /// Agrega un producto. Si el resultado no es <see cref="ResultadoAgregar.Agregado"/> el carrito no cambia.
    /// Una línea (producto + observación) nunca supera <see cref="CantidadMaxima"/>: pasarse se rechaza, no se recorta.
    /// </summary>
    public ResultadoAgregar Agregar(ProductoDto producto, int cantidad = 1, string? observacion = null)
    {
        if (!producto.Disponible)
        {
            return ResultadoAgregar.NoDisponible;
        }

        if (cantidad < 1)
        {
            return ResultadoAgregar.CantidadInvalida;
        }

        if (cantidad > CantidadMaxima)
        {
            return ResultadoAgregar.CantidadMaximaSuperada;
        }

        var nota = Normalizar(observacion);
        var existente = _items.FirstOrDefault(i => i.Producto.Id == producto.Id && i.Observacion == nota);
        if (existente is null)
        {
            _items.Add(new ItemCarrito { Producto = producto, Cantidad = cantidad, Observacion = nota });
        }
        else if (existente.Cantidad + cantidad > CantidadMaxima)
        {
            return ResultadoAgregar.CantidadMaximaSuperada;
        }
        else
        {
            existente.Cantidad += cantidad;
        }

        Notificar();
        return ResultadoAgregar.Agregado;
    }

    /// <summary>
    /// Fija la cantidad de una línea. Menor que 1 quita la línea; mayor que <see cref="CantidadMaxima"/> se rechaza
    /// y la línea queda como estaba.
    /// </summary>
    public ResultadoCambio CambiarCantidad(ItemCarrito item, int cantidad)
    {
        if (!_items.Contains(item))
        {
            return ResultadoCambio.NoEncontrado;
        }

        if (cantidad > CantidadMaxima)
        {
            return ResultadoCambio.CantidadMaximaSuperada;
        }

        if (cantidad < 1)
        {
            _items.Remove(item);
            Notificar();
            return ResultadoCambio.Quitado;
        }

        item.Cantidad = cantidad;
        Notificar();
        return ResultadoCambio.Cambiado;
    }

    /// <summary>
    /// Retira SOLO las líneas no disponibles y conserva el resto del carrito; el importe se recalcula al instante.
    /// Devuelve las líneas retiradas.
    /// </summary>
    public IReadOnlyList<ItemCarrito> QuitarNoDisponibles()
    {
        var retiradas = NoDisponibles;
        if (retiradas.Count > 0)
        {
            _items.RemoveAll(i => !i.Producto.Disponible);
            Notificar();
        }

        return retiradas;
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
        Comentario = null;
        Notificar();
    }

    /// <summary>
    /// Asocia el carrito a la mesa validada. Si cambia el local o la mesa, el carrito y la última confirmación
    /// se descartan: la sesión y los precios de otra mesa no se mezclan. Devuelve true si se vació algo.
    /// Un carrito sin dueño (guardado por la Fase 1) con productos NO se adopta en silencio: se conserva, pero queda
    /// <see cref="PendienteDeValidar"/> hasta que el usuario elija usarlo en esta mesa o empezar uno nuevo.
    /// Un carrito sin dueño y vacío se asocia directamente: no hay nada que validar.
    /// </summary>
    public bool AsignarMesa(string clave) => AsignarMesa(clave, null);

    /// <summary>
    /// Igual que <see cref="AsignarMesa(string)"/>, pero además aísla el carrito por comensal: en la misma atención, otro
    /// <paramref name="comensal"/> empieza con un carrito vacío (revisión del PR #32).
    /// </summary>
    public bool AsignarMesa(string clave, Guid? comensal)
    {
        if (MesaClave == clave && comensal is { } nuevo && ComensalId is { } actual && actual != nuevo)
        {
            var habiaAlgo = _items.Count > 0 || UltimoPedido is not null;
            _items.Clear();
            UltimoPedido = null;
            Comentario = null;
            ComensalId = nuevo;
            MesaAtencion = clave;
            Notificar();
            return habiaAlgo;
        }

        if (comensal is not null && ComensalId != comensal && (MesaClave != clave || ComensalId is null))
        {
            ComensalId = comensal;
        }

        if (MesaClave == clave)
        {
            if (MesaAtencion != clave)
            {
                MesaAtencion = clave;
                Notificar();
            }

            return false;
        }

        var vaciado = false;
        if (MesaClave is not null && (_items.Count > 0 || UltimoPedido is not null))
        {
            _items.Clear();
            UltimoPedido = null;
            Comentario = null;
            vaciado = true;
        }

        MesaAtencion = clave;
        if (_items.Count == 0)
        {
            MesaClave = clave;
        }

        Notificar();
        return vaciado;
    }

    /// <summary>
    /// El usuario confirma que el carrito anterior (sin mesa) es de esta atención. Solo actúa si estaba pendiente.
    /// </summary>
    public bool UsarCarritoEnMesa(string clave)
    {
        if (!PendienteDeValidar(clave))
        {
            return false;
        }

        MesaClave = clave;
        MesaAtencion = clave;
        Notificar();
        return true;
    }

    /// <summary>
    /// El usuario descarta el carrito anterior (sin mesa) y empieza uno vacío para esta mesa. Solo actúa si estaba pendiente.
    /// </summary>
    public bool EmpezarCarritoNuevo(string clave)
    {
        if (!PendienteDeValidar(clave))
        {
            return false;
        }

        _items.Clear();
        MesaClave = clave;
        MesaAtencion = clave;
        Notificar();
        return true;
    }

    public void EstablecerMedioPago(string medioPago)
    {
        // Sin pasarela habilitada, "online" se rechaza aunque llegue desde la interfaz.
        if (MediosPago.EstaHabilitado(medioPago) && medioPago != MedioPago)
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
            // Un plato que dejó de publicarse se trata como si ya no existiera.
            var vigente = carta.Productos.FirstOrDefault(p => p.Id == item.Producto.Id && p.Publicado);
            var nuevo = vigente ?? item.Producto with { Disponible = false };
            if (nuevo != item.Producto)
            {
                // Entrega 2: el cambio de precio ya no es silencioso. Se recuerda el precio que la persona vio
                // hasta que acepte el nuevo (si vuelve al precio visto, deja de ser un cambio).
                if (vigente is not null && nuevo.Precio != item.Producto.Precio)
                {
                    item.PrecioAnterior ??= item.Producto.Precio;
                    if (item.PrecioAnterior == nuevo.Precio)
                    {
                        item.PrecioAnterior = null;
                    }
                }

                item.Producto = nuevo;
                cambio = true;
            }
        }

        if (cambio)
        {
            Notificar();
        }
    }

    /// <summary>La persona revisó y acepta los precios nuevos. Devuelve true si había cambios.</summary>
    public bool AceptarCambiosDePrecio()
    {
        var hubo = false;
        foreach (var item in _items.Where(i => i.PrecioAnterior is not null))
        {
            item.PrecioAnterior = null;
            hubo = true;
        }

        if (hubo)
        {
            Notificar();
        }

        return hubo;
    }

    /// <summary>Fija el comentario general. Más de <see cref="ComentarioMaximo"/> caracteres se rechaza sin cambiarlo.</summary>
    public bool EstablecerComentario(string? comentario)
    {
        var limpio = comentario?.Trim();
        if (limpio is { Length: > ComentarioMaximo })
        {
            return false;
        }

        var nuevo = string.IsNullOrEmpty(limpio) ? null : limpio;
        if (nuevo != Comentario)
        {
            Comentario = nuevo;
            Notificar();
        }

        return true;
    }

    /// <summary>
    /// Contenido enviable del carrito (producto, cantidad, observación). Sirve para saber si el carrito cambió
    /// mientras se verificaba un envío.
    /// </summary>
    public IReadOnlyList<LineaSolicitudPedido> LineasParaEnviar()
        => _items.Select(i => new LineaSolicitudPedido(i.Producto.Id, i.Cantidad, i.Observacion)).ToList();

    /// <summary>El servidor registró el pedido: se vacía el carrito y el comentario.</summary>
    public void VaciarTrasEnvio()
    {
        _items.Clear();
        Comentario = null;
        Notificar();
    }

    /// <summary>
    /// «Volver a pedir» o «Editar una copia»: agrega las líneas de un pedido anterior con los datos de la carta vigente.
    /// Nunca envía nada. Se omiten (y se informan) los platos no publicados, agotados o que superarían el máximo por
    /// línea: esas líneas no se recortan.
    /// </summary>
    public ResultadoCopia CopiarLineas(IEnumerable<LineaPedidoDto> lineas, CartaDto carta)
    {
        var agregadas = 0;
        var omitidas = new List<string>();
        foreach (var linea in lineas)
        {
            var producto = carta.Productos.FirstOrDefault(p => p.Id == linea.ProductoId && p.Publicado);
            var resultado = producto is null ? ResultadoAgregar.NoDisponible : Agregar(producto, linea.Cantidad, linea.Observacion);
            if (resultado == ResultadoAgregar.Agregado)
            {
                agregadas++;
            }
            else
            {
                omitidas.Add(resultado == ResultadoAgregar.CantidadMaximaSuperada
                    ? $"{linea.Nombre}: superaría {CantidadMaxima} unidades por línea"
                    : $"{linea.Nombre}: ya no está disponible");
            }
        }

        return new ResultadoCopia(agregadas, omitidas);
    }

    /// <summary>Confirmación SIMULADA: arma el resumen local y vacía el carrito. No hay llamadas de red.</summary>
    public PedidoDemo? ConfirmarDemo(int? mesaNumero)
    {
        // Un carrito anterior todavía no validado para la mesa actual no se confirma como si fuera de esa atención.
        if (!PuedeConfirmar || !MediosPago.EstaHabilitado(MedioPago)
            || (MesaAtencion is not null && PendienteDeValidar(MesaAtencion)))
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
            _items.Select(i => new LineaGuardada(i.Producto, i.Cantidad, i.Observacion, i.PrecioAnterior)).ToList(),
            MedioPago,
            MesaClave,
            MesaAtencion,
            Comentario,
            ComensalId);

        // Si el navegador no deja guardar, el carrito sigue en memoria y se informa con PersistenciaFallida (no se lanza).
        var ok = await almacen.IntentarGuardarAsync(ClaveCarrito, JsonSerializer.Serialize(guardado));
        ok &= UltimoPedido is null
            ? await almacen.IntentarEliminarAsync(ClavePedido)
            : await almacen.IntentarGuardarAsync(ClavePedido, JsonSerializer.Serialize(UltimoPedido));
        PersistenciaFallida = !ok;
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
        // Un carrito que queda vacío pasa a ser de la mesa de la atención actual: así un carrito anterior que el
        // usuario vació no vuelve a pedir validación al agregar el primer producto.
        if (_items.Count == 0 && MesaAtencion is not null)
        {
            MesaClave = MesaAtencion;
        }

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

    private sealed record LineaGuardada(ProductoDto Producto, int Cantidad, string? Observacion, decimal? PrecioAnterior = null);

    private sealed record CarritoGuardado(List<LineaGuardada> Lineas, string MedioPago, string? MesaClave = null, string? MesaAtencion = null,
        string? Comentario = null, Guid? ComensalId = null);
}

/// <summary>Resultado de copiar un pedido anterior al carrito.</summary>
public sealed record ResultadoCopia(int Agregadas, IReadOnlyList<string> Omitidas);
