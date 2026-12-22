using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using PosCafeteria.Dominio;

namespace CafeDeMamaOliPOS.Modelos;

// ============================================================================
// Presentación de la simulación de salones y mesas (Fase 1): colores, etiquetas,
// formatos de moneda y ViewModels con INotifyPropertyChanged. Las reglas de
// negocio y los cálculos viven en PosCafeteria.Dominio.SalonesMesasSimulacion.
// ============================================================================

public sealed record ColoresEstadoMesa(string BordeHex, string FondoHex, string TextoHex);

public static class FormatoSimulacion
{
    public static string Moneda(decimal valor) => $"S/ {valor:0.00}";

    /// <summary>Texto del resumen inferior de MesasWindow a partir de los datos de dominio.</summary>
    public static string TextoBarraSeleccion(ResumenBarraSeleccion? r)
    {
        if (r is null) return string.Empty;
        var cabecera = $"Seleccionada: {r.CodigoMesa} ({r.SalonNombre})";
        if (r.TienePedidosIndividuales)
        {
            var pedidos = r.PedidosSeleccionados.Count == 0
                ? "ningún pedido marcado"
                : $"marcados: {string.Join(", ", r.PedidosSeleccionados)}";
            return $"{cabecera} · {r.CantidadPedidos} pedidos / {r.CantidadComensales} comensales · Consumo: {Moneda(r.ConsumoTotal)} · Pagado: {Moneda(r.Pagado)} · Pendiente: {Moneda(r.SaldoPendiente)} · Seleccionado para cobrar: {Moneda(r.ImporteSeleccionado)} ({pedidos}) · Excluidos (pagados): {r.CantidadExcluidos} (Simulación)";
        }

        var estados = $"Ocupación: {r.Ocupacion} · QR: {r.Qr} · Prep: {r.Preparacion} · Pago: {r.Pago}";
        var criterio = r.EsCuentaCompletaSinDesglose
            ? SalonesMesasSimulacion.IndicadorCuentaCompletaSinDesglose
            : SalonesMesasSimulacion.IndicadorSinSaldoPendiente;
        return $"{cabecera} · {estados} · Consumo: {Moneda(r.ConsumoTotal)} · Pagado: {Moneda(r.Pagado)} · Pendiente: {Moneda(r.SaldoPendiente)} · Seleccionado para cobrar: {Moneda(r.ImporteSeleccionado)} · {criterio} (Simulación)";
    }
}

public static class PaletaEstadosMesa
{
    public static ColoresEstadoMesa ColoresOcupacion(EstadoOcupacionMesa estado) => estado switch
    {
        EstadoOcupacionMesa.Disponible => new("#15803D", "#DCFCE7", "#166534"),
        EstadoOcupacionMesa.Ocupada => new("#1E293B", "#E2E8F0", "#1E293B"),
        EstadoOcupacionMesa.Reservada => new("#1D4ED8", "#DBEAFE", "#1E40AF"),
        _ => new("#475569", "#F1F5F9", "#475569")
    };

    public static (string Fondo, string Texto) ColoresQr(EstadoQrMesa qr) => qr switch
    {
        EstadoQrMesa.Activo => ("#CCFBF1", "#0F766E"),
        EstadoQrMesa.PorConfirmar => ("#FEF3C7", "#92400E"),
        _ => ("#F1F5F9", "#475569")
    };

    public static (string Fondo, string Texto) ColoresPreparacion(EstadoPreparacionMesa p) => p switch
    {
        EstadoPreparacionMesa.PendienteAceptacion => ("#F3E8FF", "#7C3AED"),
        EstadoPreparacionMesa.EnPreparacion => ("#E0F2FE", "#0369A1"),
        EstadoPreparacionMesa.Listo => ("#CCFBF1", "#0F766E"),
        _ => ("#F1F5F9", "#475569")
    };

    public static (string Fondo, string Texto) ColoresPago(EstadoPagoMesa p) => p switch
    {
        EstadoPagoMesa.Pagado => ("#DCFCE7", "#166534"),
        EstadoPagoMesa.PagoParcial or EstadoPagoMesa.PendienteCobro => ("#FEF3C7", "#B45309"),
        _ => ("#F1F5F9", "#475569")
    };

    public static (string Fondo, string Texto) ColoresCobroPedido(PedidoComensalDemo p) =>
        !p.PuedeSeleccionarseParaCobro ? ("#DCFCE7", "#166534")
        : p.EsPagoParcial ? ("#FEF3C7", "#92400E")
        : ("#E0F2FE", "#0369A1");
}

public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Notificar([CallerMemberName] string? propiedad = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propiedad));
}

/// <summary>Tarjeta de mesa simulada.</summary>
public sealed class MesaSimuladaViewModel
{
    public MesaSimuladaViewModel(MesaPrototipo mesa) => Mesa = mesa;

    public MesaPrototipo Mesa { get; }

    public string EtiquetaMesa => Mesa.EtiquetaMesa;
    public string SalonNombre => Mesa.SalonNombre;
    public string Estado => Mesa.Estado;
    public string CapacidadTexto => $"Capacidad: {Mesa.Capacidad} personas";

    public string EtiquetaOcupacion => $"Ocupación: {Mesa.Estado}";
    public string EtiquetaQr => $"QR: {Mesa.EstadoQr}";
    public string EtiquetaPreparacion => $"Prep: {Mesa.EstadoPreparacion}";
    public string EtiquetaPago => $"Pago: {Mesa.EstadoPago}";

    public string ConsumoTexto => Mesa.TotalConsumoEfectivo > 0m
        ? FormatoSimulacion.Moneda(Mesa.TotalConsumoEfectivo)
        : "Sin consumo";

    public string BordeEstadoHex => PaletaEstadosMesa.ColoresOcupacion(Mesa.Ocupacion).BordeHex;
    public string FondoEstadoHex => PaletaEstadosMesa.ColoresOcupacion(Mesa.Ocupacion).FondoHex;
    public string TextoEstadoHex => PaletaEstadosMesa.ColoresOcupacion(Mesa.Ocupacion).TextoHex;

    public string QrBadgeFondoHex => PaletaEstadosMesa.ColoresQr(Mesa.Qr).Fondo;
    public string QrBadgeTextoHex => PaletaEstadosMesa.ColoresQr(Mesa.Qr).Texto;
    public string PrepBadgeFondoHex => PaletaEstadosMesa.ColoresPreparacion(Mesa.Preparacion).Fondo;
    public string PrepBadgeTextoHex => PaletaEstadosMesa.ColoresPreparacion(Mesa.Preparacion).Texto;
    public string PagoBadgeFondoHex => PaletaEstadosMesa.ColoresPago(Mesa.Pago).Fondo;
    public string PagoBadgeTextoHex => PaletaEstadosMesa.ColoresPago(Mesa.Pago).Texto;
}

/// <summary>Pedido individual en el panel lateral, con selección editable.</summary>
public sealed class PedidoIndividualViewModel : ViewModelBase
{
    private readonly SeleccionCobroSimulada _seleccion;

    public PedidoIndividualViewModel(PedidoComensalDemo pedido, SeleccionCobroSimulada seleccion)
    {
        Pedido = pedido;
        _seleccion = seleccion;
    }

    public PedidoComensalDemo Pedido { get; }
    public string Codigo => Pedido.Codigo;
    public string Comensal => Pedido.Comensal;
    public string Descripcion => Pedido.Descripcion;

    /// <summary>Si el pedido PUEDE seleccionarse (tiene saldo pendiente).</summary>
    public bool PuedeSeleccionarseParaCobro => Pedido.PuedeSeleccionarseParaCobro;

    /// <summary>Si el pedido ESTÁ seleccionado ahora (editable por el cajero).</summary>
    public bool EstaSeleccionadoParaCobro
    {
        get => _seleccion.EstaSeleccionado(Pedido.Codigo);
        set
        {
            if (!_seleccion.EstablecerSeleccion(Pedido.Codigo, value))
            {
                // Pedido pagado o inexistente: nunca queda seleccionado.
                Notificar();
                return;
            }
            Notificar();
            SeleccionModificada?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SeleccionModificada;

    internal void RefrescarSeleccion() => Notificar(nameof(EstaSeleccionadoParaCobro));

    public string EstadoCobroEtiqueta => !Pedido.PuedeSeleccionarseParaCobro
        ? "Pagado · Excluido"
        : Pedido.EsPagoParcial
            ? $"Pago parcial · Pend. {FormatoSimulacion.Moneda(Pedido.SaldoPendiente)}"
            : "Pendiente de cobro";

    public string EstadoCobroFondoHex => PaletaEstadosMesa.ColoresCobroPedido(Pedido).Fondo;
    public string EstadoCobroTextoHex => PaletaEstadosMesa.ColoresCobroPedido(Pedido).Texto;

    public string TotalTexto => FormatoSimulacion.Moneda(Pedido.Total);
    public string PagadoTexto => FormatoSimulacion.Moneda(Pedido.Pagado);
    public string SaldoTexto => FormatoSimulacion.Moneda(Pedido.SaldoPendiente);
}

/// <summary>Detalle lateral de la mesa seleccionada y su selección simulada de cobro.</summary>
public sealed class DetalleMesaViewModel : ViewModelBase
{
    private SeleccionCobroSimulada? _seleccion;

    /// <summary>Se dispara en cada cambio de selección individual, Desmarcar todos, cambio de mesa o limpieza.</summary>
    public event EventHandler? SeleccionCambiada;

    public MesaSimuladaViewModel? MesaVista { get; private set; }
    public MesaPrototipo? Mesa => MesaVista?.Mesa;
    public SeleccionCobroSimulada? Seleccion => _seleccion;
    public ObservableCollection<PedidoIndividualViewModel> Pedidos { get; } = new();

    public bool HayMesaSeleccionada => Mesa is not null;
    public string? CodigoMesaSeleccionada => Mesa?.EtiquetaMesa;

    public void Seleccionar(MesaPrototipo mesa)
    {
        MesaVista = new MesaSimuladaViewModel(mesa);
        _seleccion = new SeleccionCobroSimulada(mesa.PedidosEfectivos);
        Pedidos.Clear();
        foreach (var p in mesa.PedidosEfectivos)
        {
            var vm = new PedidoIndividualViewModel(p, _seleccion);
            vm.SeleccionModificada += (_, _) => NotificarImportes();
            Pedidos.Add(vm);
        }
        NotificarTodo();
    }

    public void Limpiar()
    {
        MesaVista = null;
        _seleccion = null;
        Pedidos.Clear();
        NotificarTodo();
    }

    public void DesmarcarTodos()
    {
        _seleccion?.DesmarcarTodos();
        foreach (var p in Pedidos) p.NotificarSeleccion();
        NotificarImportes();
    }

    public ResumenMesaSimulada? Resumen => Mesa is null ? null : SalonesMesasSimulacion.CalcularResumen(Mesa, _seleccion);

    public string ConsumoTexto => Resumen is null ? "-" : FormatoSimulacion.Moneda(Resumen.ConsumoTotal);
    public string PagadoTexto => Resumen is null ? "-" : FormatoSimulacion.Moneda(Resumen.Pagado);
    public string PendienteTexto => Resumen is null ? "-" : FormatoSimulacion.Moneda(Resumen.SaldoPendiente);
    public string SeleccionadoTexto => Resumen is null ? "-" : FormatoSimulacion.Moneda(Resumen.ImporteSeleccionado);

    /// <summary>Texto del resumen inferior (TxtSeleccion), generado desde los datos de dominio.</summary>
    public string ResumenSeleccionTexto =>
        FormatoSimulacion.TextoBarraSeleccion(SalonesMesasSimulacion.CrearResumenBarraSeleccion(Mesa, _seleccion));

    /// <summary>Indicador de criterio de cobro para mesas sin desglose por comensal (vacío si no aplica).</summary>
    public string IndicadorCuentaTexto
    {
        get
        {
            if (Mesa is null || Mesa.TienePedidosIndividuales) return string.Empty;
            return SalonesMesasSimulacion.EsCuentaCompletaSinDesglose(Mesa)
                ? $"{SalonesMesasSimulacion.IndicadorCuentaCompletaSinDesglose} · Seleccionado: {SeleccionadoTexto}"
                : SalonesMesasSimulacion.IndicadorSinSaldoPendiente;
        }
    }

    public bool MostrarIndicadorCuenta => Mesa is not null && !Mesa.TienePedidosIndividuales;

    /// <summary>Cuenta simulada para el boceto de caja, o null si no hay mesa seleccionada.</summary>
    public CuentaCajaSimulada? CrearCuentaParaCaja() =>
        Mesa is null ? null : SalonesMesasSimulacion.CrearCuentaCaja(Mesa, _seleccion);

    private void NotificarImportes()
    {
        Notificar(nameof(SeleccionadoTexto));
        Notificar(nameof(ResumenSeleccionTexto));
        Notificar(nameof(Resumen));
        Notificar(nameof(IndicadorCuentaTexto));
        SeleccionCambiada?.Invoke(this, EventArgs.Empty);
    }

    private void NotificarTodo()
    {
        Notificar(nameof(Mesa));
        Notificar(nameof(MesaVista));
        Notificar(nameof(HayMesaSeleccionada));
        Notificar(nameof(CodigoMesaSeleccionada));
        Notificar(nameof(ConsumoTexto));
        Notificar(nameof(PagadoTexto));
        Notificar(nameof(PendienteTexto));
        Notificar(nameof(MostrarIndicadorCuenta));
        NotificarImportes();
    }
}

internal static class PedidoIndividualViewModelExtensiones
{
    public static void NotificarSeleccion(this PedidoIndividualViewModel vm) =>
        vm.EstaSeleccionadoParaCobro = vm.EstaSeleccionadoParaCobro;
}
