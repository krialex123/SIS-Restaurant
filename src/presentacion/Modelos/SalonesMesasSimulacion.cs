using System;
using System.Collections.Generic;
using System.Linq;

namespace CafeDeMamaOliPOS.Modelos;

public sealed record ColoresEstadoMesa(string BordeHex, string FondoHex, string TextoHex);

public sealed record PedidoComensalDemo(
    string Codigo,
    string Comensal,
    string Descripcion,
    decimal Total,
    decimal Pagado,
    bool PagadoCompleto)
{
    public decimal Saldo => Math.Max(0m, Total - Pagado);
    public bool SeleccionableParaCobro => !PagadoCompleto && Saldo > 0m;

    public string EstadoCobroEtiqueta => PagadoCompleto || Saldo <= 0m
        ? "Pagado · Excluido"
        : Pagado > 0m
            ? $"Pago parcial · Pend. S/ {Saldo:0.00}"
            : "Pendiente de cobro";

    public string EstadoCobroFondoHex => PagadoCompleto || Saldo <= 0m
        ? "#DCFCE7"
        : Pagado > 0m
            ? "#FEF3C7"
            : "#E0F2FE";

    public string EstadoCobroTextoHex => PagadoCompleto || Saldo <= 0m
        ? "#166534"
        : Pagado > 0m
            ? "#92400E"
            : "#0369A1";

    public string TotalTexto => $"S/ {Total:0.00}";
    public string PagadoTexto => $"S/ {Pagado:0.00}";
    public string SaldoTexto => $"S/ {Saldo:0.00}";

    public string ResumenCobro => PagadoCompleto
        ? $"{Codigo} pagado (excluido · S/ {Saldo:0.00})"
        : $"{Codigo} saldo S/ {Saldo:0.00}";
}

public sealed record MesaPrototipo(
    int Numero,
    string SalonNombre,
    int Capacidad,
    string Estado,
    bool QrActivo,
    decimal Consumo,
    string? CodigoPersonalizado = null,
    string? IndicadorOperativo = null,
    string EstadoQr = "Inactivo",
    string EstadoPreparacion = "Sin pedido",
    string EstadoPago = "Sin consumo",
    IReadOnlyList<PedidoComensalDemo>? Pedidos = null)
{
    public string EtiquetaMesa => string.IsNullOrWhiteSpace(CodigoPersonalizado)
        ? $"Mesa {Numero:00}"
        : CodigoPersonalizado;

    public string CapacidadTexto => $"Capacidad: {Capacidad} personas";

    public bool EsQrActivo =>
        QrActivo && string.Equals(EstadoQr, "Activo", StringComparison.OrdinalIgnoreCase);

    public bool EsQrPorConfirmar =>
        string.Equals(EstadoQr, "Por confirmar", StringComparison.OrdinalIgnoreCase);

    public string EtiquetaOcupacion => $"Ocupación: {Estado}";

    public string EtiquetaQr => EsQrActivo
        ? "QR: Activo"
        : EsQrPorConfirmar
            ? "QR: Por confirmar"
            : "QR: Inactivo";

    public string EtiquetaPreparacion => $"Prep: {EstadoPreparacion}";

    public string EtiquetaPago => $"Pago: {EstadoPago}";

    public string DetalleQr
    {
        get
        {
            var qr = EsQrActivo ? "QR activo" : EsQrPorConfirmar ? "QR por confirmar" : "QR inactivo";
            return string.IsNullOrWhiteSpace(IndicadorOperativo)
                ? $"Mesa · {qr}"
                : $"{IndicadorOperativo} · {qr}";
        }
    }

    public IReadOnlyList<PedidoComensalDemo> PedidosEfectivos => Pedidos ?? Array.Empty<PedidoComensalDemo>();

    public decimal TotalConsumoEfectivo => PedidosEfectivos.Count > 0
        ? PedidosEfectivos.Sum(p => p.Total)
        : Consumo;

    public decimal TotalPagadoEfectivo => PedidosEfectivos.Count > 0
        ? PedidosEfectivos.Sum(p => p.Pagado)
        : (string.Equals(EstadoPago, "Pagado", StringComparison.OrdinalIgnoreCase) ? Consumo : 0m);

    public decimal SaldoPendienteEfectivo => PedidosEfectivos.Count > 0
        ? PedidosEfectivos.Where(p => p.SeleccionableParaCobro).Sum(p => p.Saldo)
        : Math.Max(0m, TotalConsumoEfectivo - TotalPagadoEfectivo);

    public int CantidadComensales => PedidosEfectivos.Count > 0
        ? PedidosEfectivos.Select(p => p.Comensal).Distinct(StringComparer.OrdinalIgnoreCase).Count()
        : 0;

    public int CantidadPedidosExcluidos => PedidosEfectivos.Count(p => !p.SeleccionableParaCobro);

    public bool TienePedidosIndividuales => PedidosEfectivos.Count > 0;

    public string ConsumoTexto => TotalConsumoEfectivo > 0 ? $"S/ {TotalConsumoEfectivo:0.00}" : "Sin consumo";
    public string TotalPagadoTexto => $"S/ {TotalPagadoEfectivo:0.00}";
    public string SaldoPendienteTexto => $"S/ {SaldoPendienteEfectivo:0.00}";

    public ColoresEstadoMesa ColoresOcupacion => SalonesMesasSimulacion.ObtenerColoresOcupacion(Estado);
    public string BordeEstadoHex => ColoresOcupacion.BordeHex;
    public string FondoEstadoHex => ColoresOcupacion.FondoHex;
    public string TextoEstadoHex => ColoresOcupacion.TextoHex;

    public string QrBadgeFondoHex => EsQrActivo ? "#CCFBF1" : EsQrPorConfirmar ? "#FEF3C7" : "#F1F5F9";
    public string QrBadgeTextoHex => EsQrActivo ? "#0F766E" : EsQrPorConfirmar ? "#92400E" : "#475569";

    public string PrepBadgeFondoHex => EstadoPreparacion switch
    {
        "Pend. aceptación" => "#F3E8FF",
        "En preparación" => "#E0F2FE",
        "Listo" => "#CCFBF1",
        _ => "#F1F5F9"
    };

    public string PrepBadgeTextoHex => EstadoPreparacion switch
    {
        "Pend. aceptación" => "#7C3AED",
        "En preparación" => "#0369A1",
        "Listo" => "#0F766E",
        _ => "#475569"
    };

    public string PagoBadgeFondoHex => EstadoPago switch
    {
        "Pagado" => "#DCFCE7",
        "Pago parcial" or "Pend. cobro" => "#FEF3C7",
        _ => "#F1F5F9"
    };

    public string PagoBadgeTextoHex => EstadoPago switch
    {
        "Pagado" => "#166534",
        "Pago parcial" or "Pend. cobro" => "#B45309",
        _ => "#475569"
    };

    public string ResumenSeleccionSimulacion
    {
        get
        {
            if (PedidosEfectivos.Count == 0)
                return $"Seleccionada: {EtiquetaMesa} ({SalonNombre}) · {EtiquetaOcupacion} · {EtiquetaQr} · {EtiquetaPreparacion} · {EtiquetaPago} · {ConsumoTexto} (Simulación)";

            return $"Seleccionada: {EtiquetaMesa} ({SalonNombre}) · {PedidosEfectivos.Count} pedidos / {CantidadComensales} comensales · Consumo: S/ {TotalConsumoEfectivo:0.00} · Pagado: S/ {TotalPagadoEfectivo:0.00} · Pendiente: S/ {SaldoPendienteEfectivo:0.00} · Excluidos (pagados): {CantidadPedidosExcluidos} (Simulación)";
        }
    }
}

public static class SalonesMesasSimulacion
{
    public const string SalonExtenso = "Salón Panorámico de Eventos y Grupos";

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

    public static ColoresEstadoMesa ObtenerColoresOcupacion(string estado) => estado switch
    {
        "Disponible" or "Libre" => new("#15803D", "#DCFCE7", "#166534"),
        "Ocupada" => new("#1E293B", "#E2E8F0", "#1E293B"),
        "Reservada" => new("#1D4ED8", "#DBEAFE", "#1E40AF"),
        "Fuera de servicio" => new("#475569", "#F1F5F9", "#475569"),
        _ => new("#CBD5E1", "#F1F5F9", "#0F172A")
    };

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
            new(1, "Salón Principal", 4, "Disponible", false, 0m, "M-01", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(2, "Salón Principal", 4, "Ocupada", true, 84.50m, "M-02", "En preparación", "Activo", "En preparación", "Pend. cobro"),
            new(3, "Salón Principal", 2, "Ocupada", false, 26.00m, "M-03", "Pend. aceptación", "Por confirmar", "Pend. aceptación", "Pend. cobro"),
            new(4, "Salón Principal", 6, "Ocupada", true, 202.00m, "M-04", "En preparación", "Activo", "En preparación", "Pago parcial", pedidosCuatroComensales),
            new(5, "Terraza", 4, "Disponible", false, 0m, "T-05", null, "Inactivo", "Sin pedido", "Pagado"),
            new(6, "Terraza", 2, "Ocupada", true, 52.00m, "T-06", "Listo", "Activo", "Listo", "Pend. cobro"),
            new(7, "Terraza", 4, "Reservada", false, 0m, "T-10", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(8, "Segundo Piso", 6, "Fuera de servicio", false, 0m, "P2-08", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(9, SalonExtenso, 8, "Ocupada", true, 315.00m, "VIP-1", "Pend. cobro", "Activo", "Listo", "Pend. cobro"),
            new(10, SalonExtenso, 6, "Reservada", false, 0m, "VIP-2", "Pend. aceptación", "Por confirmar", "Pend. aceptación", "Sin consumo"),
            new(11, SalonExtenso, 10, "Disponible", false, 0m, "VIP-10", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(12, "Segundo Piso", 4, "Ocupada", true, 96.50m, "P2-12", "En preparación", "Activo", "En preparación", "Pend. cobro")
        ];
    }

    public static List<MesaPrototipo> FiltrarMesas(IEnumerable<MesaPrototipo> mesas, string salon, string estado) =>
        mesas.Where(m =>
            (string.Equals(salon, "Todos", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(m.SalonNombre, salon, StringComparison.OrdinalIgnoreCase)) &&
            (string.Equals(estado, "Todos", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(m.Estado, estado, StringComparison.OrdinalIgnoreCase) ||
             (string.Equals(estado, "QR activo", StringComparison.OrdinalIgnoreCase) && m.EsQrActivo) ||
             (string.Equals(estado, "QR por confirmar", StringComparison.OrdinalIgnoreCase) && m.EsQrPorConfirmar) ||
             string.Equals(m.EstadoPreparacion, estado, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(m.EstadoPago, estado, StringComparison.OrdinalIgnoreCase)))
        .ToList();
}
