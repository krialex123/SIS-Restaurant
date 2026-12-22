using System;
using System.Collections.Generic;
using System.Linq;

namespace PosCafeteria.Dominio;

// ============================================================================
// Simulación de salones, mesas y pedidos individuales (Fase 1).
// Solo reglas de negocio, datos ficticios y cálculos. Sin colores, etiquetas
// visuales, formatos de presentación ni controles WPF (eso vive en
// src/presentacion/Modelos). No accede a SQLite ni a servicios reales.
// ============================================================================

public enum EstadoOcupacionMesa { Disponible, Ocupada, Reservada, FueraDeServicio }
public enum EstadoQrMesa { Inactivo, Activo, PorConfirmar }
public enum EstadoPreparacionMesa { SinPedido, PendienteAceptacion, EnPreparacion, Listo }
public enum EstadoPagoMesa { SinConsumo, PendienteCobro, PagoParcial, Pagado }

public static class EstadosMesaTexto
{
    public const string Todos = "Todos";

    public static string Texto(this EstadoOcupacionMesa e) => e switch
    {
        EstadoOcupacionMesa.Disponible => "Disponible",
        EstadoOcupacionMesa.Ocupada => "Ocupada",
        EstadoOcupacionMesa.Reservada => "Reservada",
        _ => "Fuera de servicio"
    };

    public static string Texto(this EstadoQrMesa e) => e switch
    {
        EstadoQrMesa.Activo => "Activo",
        EstadoQrMesa.PorConfirmar => "Por confirmar",
        _ => "Inactivo"
    };

    public static string Texto(this EstadoPreparacionMesa e) => e switch
    {
        EstadoPreparacionMesa.PendienteAceptacion => "Pend. aceptación",
        EstadoPreparacionMesa.EnPreparacion => "En preparación",
        EstadoPreparacionMesa.Listo => "Listo",
        _ => "Sin pedido"
    };

    public static string Texto(this EstadoPagoMesa e) => e switch
    {
        EstadoPagoMesa.PendienteCobro => "Pend. cobro",
        EstadoPagoMesa.PagoParcial => "Pago parcial",
        EstadoPagoMesa.Pagado => "Pagado",
        _ => "Sin consumo"
    };
}

/// <summary>Pedido individual de un comensal dentro de una atención simulada.</summary>
public sealed record PedidoComensalDemo(
    string Codigo,
    string Comensal,
    string Descripcion,
    decimal Total,
    decimal Pagado,
    bool PagadoCompleto)
{
    /// <summary>Saldo restante del pedido (en pagos parciales, solo lo que falta).</summary>
    public decimal SaldoPendiente => Math.Max(0m, Total - Pagado);

    /// <summary>Compatibilidad con el nombre anterior.</summary>
    public decimal Saldo => SaldoPendiente;

    /// <summary>Un pedido solo puede seleccionarse si le queda saldo pendiente.</summary>
    public bool PuedeSeleccionarseParaCobro => !PagadoCompleto && SaldoPendiente > 0m;

    /// <summary>Compatibilidad con el nombre anterior (indica si PUEDE seleccionarse).</summary>
    public bool SeleccionableParaCobro => PuedeSeleccionarseParaCobro;

    public bool EsPagoParcial => PuedeSeleccionarseParaCobro && Pagado > 0m;
}

/// <summary>Mesa simulada con cuatro ejes independientes: ocupación, QR, preparación y pago.</summary>
public sealed record MesaPrototipo(
    int Numero,
    string SalonNombre,
    int Capacidad,
    EstadoOcupacionMesa Ocupacion,
    EstadoQrMesa Qr,
    decimal Consumo,
    string? CodigoPersonalizado = null,
    EstadoPreparacionMesa Preparacion = EstadoPreparacionMesa.SinPedido,
    EstadoPagoMesa Pago = EstadoPagoMesa.SinConsumo,
    IReadOnlyList<PedidoComensalDemo>? Pedidos = null)
{
    public string EtiquetaMesa => string.IsNullOrWhiteSpace(CodigoPersonalizado)
        ? $"Mesa {Numero:00}"
        : CodigoPersonalizado;

    // Textos canónicos de estado (los mismos que usan los filtros).
    public string Estado => Ocupacion.Texto();
    public string EstadoQr => Qr.Texto();
    public string EstadoPreparacion => Preparacion.Texto();
    public string EstadoPago => Pago.Texto();

    public bool QrActivo => Qr == EstadoQrMesa.Activo;
    public bool EsQrActivo => Qr == EstadoQrMesa.Activo;
    public bool EsQrPorConfirmar => Qr == EstadoQrMesa.PorConfirmar;

    public IReadOnlyList<PedidoComensalDemo> PedidosEfectivos => Pedidos ?? Array.Empty<PedidoComensalDemo>();

    public decimal TotalConsumoEfectivo => PedidosEfectivos.Count > 0
        ? PedidosEfectivos.Sum(p => p.Total)
        : Consumo;

    public decimal TotalPagadoEfectivo => PedidosEfectivos.Count > 0
        ? PedidosEfectivos.Sum(p => p.Pagado)
        : (Pago == EstadoPagoMesa.Pagado ? Consumo : 0m);

    public decimal SaldoPendienteEfectivo => PedidosEfectivos.Count > 0
        ? PedidosEfectivos.Where(p => p.PuedeSeleccionarseParaCobro).Sum(p => p.SaldoPendiente)
        : Math.Max(0m, TotalConsumoEfectivo - TotalPagadoEfectivo);

    public int CantidadComensales => PedidosEfectivos
        .Select(p => p.Comensal)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Count();

    public int CantidadPedidos => PedidosEfectivos.Count;

    public int CantidadPedidosExcluidos => PedidosEfectivos.Count(p => !p.PuedeSeleccionarseParaCobro);

    public bool TienePedidosIndividuales => PedidosEfectivos.Count > 0;
}

/// <summary>
/// Selección simulada de pedidos para cobrar. Diferencia "puede seleccionarse"
/// (regla de negocio) de "está seleccionado" (decisión del cajero).
/// </summary>
public sealed class SeleccionCobroSimulada
{
    private readonly List<PedidoComensalDemo> _pedidos;
    private readonly HashSet<string> _seleccionados = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="seleccionarPendientesPorDefecto">Si es true, los pedidos con saldo quedan marcados al inicio.</param>
    public SeleccionCobroSimulada(IEnumerable<PedidoComensalDemo> pedidos, bool seleccionarPendientesPorDefecto = true)
    {
        _pedidos = pedidos.ToList();
        if (seleccionarPendientesPorDefecto)
            foreach (var p in _pedidos.Where(p => p.PuedeSeleccionarseParaCobro))
                _seleccionados.Add(p.Codigo);
    }

    public IReadOnlyList<PedidoComensalDemo> Pedidos => _pedidos;

    public bool PuedeSeleccionarse(string codigo) =>
        Buscar(codigo)?.PuedeSeleccionarseParaCobro ?? false;

    public bool EstaSeleccionado(string codigo) =>
        _seleccionados.Contains(codigo) && PuedeSeleccionarse(codigo);

    /// <summary>Marca o desmarca un pedido. Devuelve false si el pedido no existe o no puede seleccionarse.</summary>
    public bool EstablecerSeleccion(string codigo, bool seleccionado)
    {
        if (!PuedeSeleccionarse(codigo))
        {
            _seleccionados.Remove(codigo);
            return false;
        }

        if (seleccionado) _seleccionados.Add(codigo);
        else _seleccionados.Remove(codigo);
        return true;
    }

    public void DesmarcarTodos() => _seleccionados.Clear();

    public void MarcarTodosLosPendientes()
    {
        foreach (var p in _pedidos.Where(p => p.PuedeSeleccionarseParaCobro))
            _seleccionados.Add(p.Codigo);
    }

    public IReadOnlyList<PedidoComensalDemo> PedidosSeleccionados =>
        _pedidos.Where(p => EstaSeleccionado(p.Codigo)).ToList();

    /// <summary>Suma únicamente el saldo restante de los pedidos seleccionados.</summary>
    public decimal ImporteSeleccionado => PedidosSeleccionados.Sum(p => p.SaldoPendiente);

    public int CantidadSeleccionados => PedidosSeleccionados.Count;

    private PedidoComensalDemo? Buscar(string codigo) =>
        _pedidos.FirstOrDefault(p => string.Equals(p.Codigo, codigo, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Resumen de importes de una mesa, con el importe seleccionado para cobrar.</summary>
public sealed record ResumenMesaSimulada(
    decimal ConsumoTotal,
    decimal Pagado,
    decimal SaldoPendiente,
    decimal ImporteSeleccionado,
    int CantidadPedidos,
    int CantidadComensales,
    int CantidadSeleccionados,
    bool EsCuentaCompletaSinDesglose = false);

public sealed record ResultadoSeleccionFiltro(
    MesaPrototipo? MesaSeleccionada,
    bool SeleccionConservada,
    bool SinResultados,
    string Mensaje);

public sealed record PedidoCuentaCajaSimulada(
    string Codigo,
    string Comensal,
    string Descripcion,
    decimal Importe,
    decimal Pagado,
    decimal SaldoPendiente,
    bool PuedeSeleccionarseParaCobro,
    bool EstaSeleccionadoParaCobro);

/// <summary>Cuenta simulada que MesasWindow entrega al boceto de caja.</summary>
public sealed record CuentaCajaSimulada(
    string CodigoMesa,
    string SalonNombre,
    int CantidadComensales,
    int CantidadPedidos,
    decimal ConsumoTotal,
    decimal Pagado,
    decimal SaldoPendiente,
    IReadOnlyList<PedidoCuentaCajaSimulada> Pedidos,
    IReadOnlyList<string> PedidosSeleccionados,
    decimal ImporteSeleccionado,
    bool EsCuentaPorDefecto,
    bool EsCuentaCompletaSinDesglose = false);

public static class SalonesMesasSimulacion
{
    public const string SalonExtenso = "Salón Panorámico de Eventos y Grupos";
    public const string MesaCuentaPorDefecto = "M-04";

    public const string MensajeSinMesaSeleccionada =
        "Ninguna mesa seleccionada. Elige una mesa del listado para ver su detalle (Simulación).";

    /// <summary>Indicador único para mesas con saldo pendiente pero sin pedidos individuales desglosados.</summary>
    public const string IndicadorCuentaCompletaSinDesglose = "Cuenta completa de mesa sin desglose por comensal";

    public const string IndicadorSinSaldoPendiente = "Sin saldo pendiente";

    public const string MensajeSinResultados =
        "No hay mesas que coincidan con el salón y el estado seleccionados (Simulación).";

    public static readonly IReadOnlyList<string> FiltrosEstado =
    [
        "Todos",
        "Disponible",
        "Ocupada",
        "Reservada",
        "Fuera de servicio",
        "QR activo",
        "QR por confirmar",
        "En preparación",
        "Pend. aceptación",
        "Listo",
        "Pend. cobro",
        "Pago parcial",
        "Pagado"
    ];

    public static IReadOnlyList<PedidoComensalDemo> CrearEjemploCuatroComensales() =>
    [
        new("P-101", "Comensal 1 (Ana)", "Entrada + Bebida", 32.00m, 32.00m, true),
        new("P-104", "Comensal 1 (Ana)", "Fondo principal", 48.00m, 0.00m, false),
        new("P-102", "Comensal 2 (Luis)", "Plato + Refresco", 40.00m, 0.00m, false),
        new("P-103", "Comensal 3 (Carla)", "Menú ejecutivo", 28.00m, 14.00m, false),
        new("P-105", "Comensal 4 (Diego)", "Plato a la carta", 54.00m, 0.00m, false)
    ];

    public static List<MesaPrototipo> CrearMesasDemo()
    {
        var pedidosCuatroComensales = CrearEjemploCuatroComensales();
        return
        [
            new(1, "Salón Principal", 4, EstadoOcupacionMesa.Disponible, EstadoQrMesa.Inactivo, 0m, "M-01"),
            new(2, "Salón Principal", 4, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.Activo, 84.50m, "M-02", EstadoPreparacionMesa.EnPreparacion, EstadoPagoMesa.PendienteCobro),
            new(3, "Salón Principal", 2, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.PorConfirmar, 26.00m, "M-03", EstadoPreparacionMesa.PendienteAceptacion, EstadoPagoMesa.PendienteCobro),
            new(4, "Salón Principal", 6, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.Activo, 202.00m, "M-04", EstadoPreparacionMesa.EnPreparacion, EstadoPagoMesa.PagoParcial, pedidosCuatroComensales),
            // T-05: disponible, sin pedido y sin consumo -> pago "Sin consumo" (antes figuraba "Pagado").
            new(5, "Terraza", 4, EstadoOcupacionMesa.Disponible, EstadoQrMesa.Inactivo, 0m, "T-05"),
            new(6, "Terraza", 2, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.Activo, 52.00m, "T-06", EstadoPreparacionMesa.Listo, EstadoPagoMesa.PendienteCobro),
            new(7, "Terraza", 4, EstadoOcupacionMesa.Reservada, EstadoQrMesa.Inactivo, 0m, "T-10"),
            new(8, "Segundo Piso", 6, EstadoOcupacionMesa.FueraDeServicio, EstadoQrMesa.Inactivo, 0m, "P2-08"),
            new(9, SalonExtenso, 8, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.Activo, 315.00m, "VIP-1", EstadoPreparacionMesa.Listo, EstadoPagoMesa.PendienteCobro),
            new(10, SalonExtenso, 6, EstadoOcupacionMesa.Reservada, EstadoQrMesa.PorConfirmar, 0m, "VIP-2", EstadoPreparacionMesa.PendienteAceptacion, EstadoPagoMesa.SinConsumo),
            new(11, SalonExtenso, 10, EstadoOcupacionMesa.Disponible, EstadoQrMesa.Inactivo, 0m, "VIP-10"),
            new(12, "Segundo Piso", 4, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.Activo, 96.50m, "P2-12", EstadoPreparacionMesa.EnPreparacion, EstadoPagoMesa.PendienteCobro)
        ];
    }

    public static List<MesaPrototipo> FiltrarMesas(IEnumerable<MesaPrototipo> mesas, string salon, string estado) =>
        mesas.Where(m =>
            (EsTodos(salon) || string.Equals(m.SalonNombre, salon, StringComparison.OrdinalIgnoreCase)) &&
            CoincideEstado(m, estado))
        .ToList();

    private static bool CoincideEstado(MesaPrototipo m, string estado) =>
        EsTodos(estado) ||
        string.Equals(m.Estado, estado, StringComparison.OrdinalIgnoreCase) ||
        (string.Equals(estado, "QR activo", StringComparison.OrdinalIgnoreCase) && m.EsQrActivo) ||
        (string.Equals(estado, "QR por confirmar", StringComparison.OrdinalIgnoreCase) && m.EsQrPorConfirmar) ||
        string.Equals(m.EstadoPreparacion, estado, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(m.EstadoPago, estado, StringComparison.OrdinalIgnoreCase);

    private static bool EsTodos(string? valor) =>
        string.IsNullOrWhiteSpace(valor) || string.Equals(valor, EstadosMesaTexto.Todos, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Decide qué mesa queda seleccionada después de filtrar: se conserva solo si
    /// sigue dentro del resultado; si no, se limpia el detalle. Con 0 resultados
    /// se informa un estado vacío.
    /// </summary>
    public static ResultadoSeleccionFiltro ResolverSeleccionTrasFiltro(
        IReadOnlyList<MesaPrototipo> mesasFiltradas,
        string? codigoMesaSeleccionadaActual)
    {
        if (mesasFiltradas.Count == 0)
            return new ResultadoSeleccionFiltro(null, false, true, MensajeSinResultados);

        if (!string.IsNullOrWhiteSpace(codigoMesaSeleccionadaActual))
        {
            var vigente = mesasFiltradas.FirstOrDefault(m =>
                string.Equals(m.EtiquetaMesa, codigoMesaSeleccionadaActual, StringComparison.OrdinalIgnoreCase));
            if (vigente is not null)
                return new ResultadoSeleccionFiltro(vigente, true, false, string.Empty);
        }

        return new ResultadoSeleccionFiltro(null, false, false, MensajeSinMesaSeleccionada);
    }

    /// <summary>
    /// Criterio único del importe seleccionado para cobrar:
    /// - Con pedidos individuales: suma del saldo restante de los pedidos marcados.
    /// - Sin pedidos individuales desglosados y con saldo pendiente > 0: cuenta completa de mesa,
    ///   se selecciona automáticamente el saldo pendiente completo.
    /// - Sin saldo pendiente: 0.
    /// </summary>
    public static decimal CalcularImporteSeleccionado(MesaPrototipo mesa, SeleccionCobroSimulada? seleccion)
    {
        if (mesa.TienePedidosIndividuales)
            return (seleccion ?? new SeleccionCobroSimulada(mesa.PedidosEfectivos)).ImporteSeleccionado;
        return mesa.SaldoPendienteEfectivo > 0m ? mesa.SaldoPendienteEfectivo : 0m;
    }

    /// <summary>True si la mesa se opera como cuenta completa (saldo pendiente sin desglose por comensal).</summary>
    public static bool EsCuentaCompletaSinDesglose(MesaPrototipo mesa) =>
        !mesa.TienePedidosIndividuales && mesa.SaldoPendienteEfectivo > 0m;

    public static ResumenMesaSimulada CalcularResumen(MesaPrototipo mesa, SeleccionCobroSimulada? seleccion) =>
        new(
            mesa.TotalConsumoEfectivo,
            mesa.TotalPagadoEfectivo,
            mesa.SaldoPendienteEfectivo,
            CalcularImporteSeleccionado(mesa, seleccion),
            mesa.CantidadPedidos,
            mesa.CantidadComensales,
            mesa.TienePedidosIndividuales ? (seleccion?.CantidadSeleccionados ?? 0) : 0,
            EsCuentaCompletaSinDesglose(mesa));

    /// <summary>
    /// Datos (sin formato de presentación) del resumen inferior de MesasWindow.
    /// Devuelve null si no hay mesa seleccionada.
    /// </summary>
    public static ResumenBarraSeleccion? CrearResumenBarraSeleccion(MesaPrototipo? mesa, SeleccionCobroSimulada? seleccion)
    {
        if (mesa is null) return null;
        var r = CalcularResumen(mesa, seleccion);
        return new ResumenBarraSeleccion(
            mesa.EtiquetaMesa,
            mesa.SalonNombre,
            mesa.Estado,
            mesa.EstadoQr,
            mesa.EstadoPreparacion,
            mesa.EstadoPago,
            r.ConsumoTotal,
            r.Pagado,
            r.SaldoPendiente,
            r.ImporteSeleccionado,
            mesa.CantidadPedidos,
            mesa.CantidadComensales,
            mesa.CantidadPedidosExcluidos,
            mesa.TienePedidosIndividuales,
            r.EsCuentaCompletaSinDesglose,
            mesa.TienePedidosIndividuales
                ? (seleccion ?? new SeleccionCobroSimulada(mesa.PedidosEfectivos)).PedidosSeleccionados.Select(p => p.Codigo).ToList()
                : Array.Empty<string>());
    }

    /// <summary>Construye la cuenta simulada que se muestra en el boceto de caja.</summary>
    public static CuentaCajaSimulada CrearCuentaCaja(MesaPrototipo mesa, SeleccionCobroSimulada? seleccion, bool esCuentaPorDefecto = false)
    {
        seleccion ??= new SeleccionCobroSimulada(mesa.PedidosEfectivos);
        var pedidos = mesa.PedidosEfectivos
            .Select(p => new PedidoCuentaCajaSimulada(
                p.Codigo, p.Comensal, p.Descripcion, p.Total, p.Pagado, p.SaldoPendiente,
                p.PuedeSeleccionarseParaCobro, seleccion.EstaSeleccionado(p.Codigo)))
            .ToList();

        return new CuentaCajaSimulada(
            mesa.EtiquetaMesa,
            mesa.SalonNombre,
            mesa.CantidadComensales,
            mesa.CantidadPedidos,
            mesa.TotalConsumoEfectivo,
            mesa.TotalPagadoEfectivo,
            mesa.SaldoPendienteEfectivo,
            pedidos,
            seleccion.PedidosSeleccionados.Select(p => p.Codigo).ToList(),
            CalcularImporteSeleccionado(mesa, seleccion),
            esCuentaPorDefecto,
            EsCuentaCompletaSinDesglose(mesa));
    }

    public static CuentaCajaSimulada CrearCuentaCajaPorDefecto()
    {
        var mesa = CrearMesasDemo().First(m => m.EtiquetaMesa == MesaCuentaPorDefecto);
        return CrearCuentaCaja(mesa, new SeleccionCobroSimulada(mesa.PedidosEfectivos), esCuentaPorDefecto: true);
    }

    /// <summary>Devuelve las contradicciones detectadas en una mesa (vacío = consistente).</summary>
    public static IReadOnlyList<string> ValidarConsistenciaMesa(MesaPrototipo m)
    {
        var errores = new List<string>();
        var id = m.EtiquetaMesa;
        void Error(string texto) => errores.Add($"{id}: {texto}");

        var consumo = m.TotalConsumoEfectivo;
        var pagado = m.TotalPagadoEfectivo;
        var pendiente = m.SaldoPendienteEfectivo;

        if (m.Consumo < 0m) Error("consumo negativo.");

        // Pago frente a importes.
        switch (m.Pago)
        {
            case EstadoPagoMesa.SinConsumo:
                if (consumo > 0m || pagado > 0m) Error("'Sin consumo' con consumo o pagos registrados.");
                break;
            case EstadoPagoMesa.PendienteCobro:
                if (consumo <= 0m) Error("'Pend. cobro' sin consumo.");
                if (pagado > 0m) Error("'Pend. cobro' con pagos registrados (debería ser 'Pago parcial').");
                if (pendiente <= 0m) Error("'Pend. cobro' sin saldo pendiente.");
                break;
            case EstadoPagoMesa.PagoParcial:
                if (pagado <= 0m || pendiente <= 0m) Error("'Pago parcial' requiere importe pagado y saldo pendiente.");
                break;
            case EstadoPagoMesa.Pagado:
                if (consumo <= 0m) Error("'Pagado' sin consumo.");
                if (pendiente > 0m) Error("'Pagado' con saldo pendiente mayor que cero.");
                break;
        }

        // Preparación frente a consumo.
        if (m.Preparacion == EstadoPreparacionMesa.SinPedido && consumo > 0m && m.Pago != EstadoPagoMesa.Pagado)
            Error("'Sin pedido' con consumo pendiente de pago.");
        if (m.Preparacion != EstadoPreparacionMesa.SinPedido && consumo <= 0m && m.Preparacion != EstadoPreparacionMesa.PendienteAceptacion)
            Error("preparación activa sin consumo.");
        if (m.Preparacion != EstadoPreparacionMesa.SinPedido && m.Pago == EstadoPagoMesa.SinConsumo && m.Preparacion != EstadoPreparacionMesa.PendienteAceptacion)
            Error("preparación activa con pago 'Sin consumo'.");

        // Ocupación frente a consumo, preparación y pago.
        if (m.Ocupacion == EstadoOcupacionMesa.Disponible)
        {
            if (consumo > 0m) Error("'Disponible' con consumo.");
            if (m.Pago != EstadoPagoMesa.SinConsumo) Error($"'Disponible' con pago '{m.EstadoPago}'.");
            if (m.Preparacion != EstadoPreparacionMesa.SinPedido) Error("'Disponible' con preparación activa.");
            if (m.Qr != EstadoQrMesa.Inactivo) Error("'Disponible' con QR activo o por confirmar.");
        }
        if (m.Ocupacion == EstadoOcupacionMesa.FueraDeServicio)
        {
            if (consumo > 0m || m.Preparacion != EstadoPreparacionMesa.SinPedido) Error("'Fuera de servicio' con consumo o preparación.");
            if (m.Qr != EstadoQrMesa.Inactivo) Error("'Fuera de servicio' con QR activo o por confirmar.");
        }
        if (m.Ocupacion == EstadoOcupacionMesa.Ocupada && consumo <= 0m && m.Preparacion == EstadoPreparacionMesa.SinPedido)
            Error("'Ocupada' sin consumo ni pedido.");

        // Pedidos individuales: coherencia interna y con la tarjeta.
        if (m.TienePedidosIndividuales)
        {
            if (m.Consumo != m.PedidosEfectivos.Sum(p => p.Total))
                Error($"consumo de tarjeta {m.Consumo:0.00} distinto de la suma de pedidos {m.PedidosEfectivos.Sum(p => p.Total):0.00}.");

            foreach (var p in m.PedidosEfectivos)
            {
                if (p.Total < 0m || p.Pagado < 0m || p.Pagado > p.Total) Error($"{p.Codigo}: importes inválidos.");
                if (p.PagadoCompleto && p.SaldoPendiente > 0m) Error($"{p.Codigo}: marcado pagado con saldo pendiente.");
                if (!p.PagadoCompleto && p.SaldoPendiente <= 0m) Error($"{p.Codigo}: sin saldo pero no marcado pagado.");
            }

            if (m.Pago == EstadoPagoMesa.Pagado && m.PedidosEfectivos.Any(p => p.PuedeSeleccionarseParaCobro))
                Error("'Pagado' con pedidos pendientes.");
            if (m.Pago == EstadoPagoMesa.PagoParcial && !(pagado > 0m && pendiente > 0m))
                Error("'Pago parcial' no coincide con los pedidos individuales.");
            if (m.CantidadComensales <= 0) Error("pedidos sin comensales.");
            if (m.CantidadComensales > m.Capacidad) Error("más comensales que capacidad.");
            if (m.PedidosEfectivos.Select(p => p.Codigo).Distinct(StringComparer.OrdinalIgnoreCase).Count() != m.CantidadPedidos)
                Error("códigos de pedido duplicados.");
        }

        return errores;
    }

    public static IReadOnlyList<string> ValidarConsistenciaSalones(IEnumerable<MesaPrototipo> mesas)
    {
        var lista = mesas.ToList();
        var errores = lista.SelectMany(ValidarConsistenciaMesa).ToList();
        var duplicadas = lista.GroupBy(m => m.EtiquetaMesa, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1);
        foreach (var g in duplicadas) errores.Add($"{g.Key}: código de mesa duplicado.");
        return errores;
    }
}

/// <summary>Datos del resumen inferior (TxtSeleccion) de MesasWindow; el formato de texto se aplica en presentación.</summary>
public sealed record ResumenBarraSeleccion(
    string CodigoMesa,
    string SalonNombre,
    string Ocupacion,
    string Qr,
    string Preparacion,
    string Pago,
    decimal ConsumoTotal,
    decimal Pagado,
    decimal SaldoPendiente,
    decimal ImporteSeleccionado,
    int CantidadPedidos,
    int CantidadComensales,
    int CantidadExcluidos,
    bool TienePedidosIndividuales,
    bool EsCuentaCompletaSinDesglose,
    IReadOnlyList<string> PedidosSeleccionados);
