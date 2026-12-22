using System.Collections.Generic;
using System.Linq;
using System.Windows;
using PosCafeteria.Dominio;

namespace CafeDeMamaOliPOS.Bocetos;

/// <summary>
/// Boceto de caja (simulación). Solo muestra la cuenta simulada recibida desde
/// Salones y Mesas o la cuenta por defecto M-04. No usa servicios ni SQLite.
/// </summary>
public partial class CajaBocetoWindow : Window
{
    public sealed record FilaPedidoCuenta(
        string Codigo,
        string Comensal,
        string ImporteTexto,
        string PagadoTexto,
        string SaldoTexto,
        string SeleccionTexto);

    public CuentaCajaSimulada Cuenta { get; }

    public CajaBocetoWindow() : this(null)
    {
    }

    /// <param name="cuenta">Cuenta simulada de la mesa seleccionada; null usa la cuenta por defecto (M-04).</param>
    public CajaBocetoWindow(CuentaCajaSimulada? cuenta)
    {
        InitializeComponent();
        // Ajuste al área de trabajo del monitor (barra de tareas y escalado); permite redimensionar.
        Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight);
        Cuenta = cuenta ?? SalonesMesasSimulacion.CrearCuentaCajaPorDefecto();
        MostrarCuenta(Cuenta);
    }

    private void MostrarCuenta(CuentaCajaSimulada c)
    {
        TxtOrigenCuenta.Text = c.EsCuentaPorDefecto
            ? $"Vista simulada de demostración · cuenta por defecto {c.CodigoMesa} (no hay mesa seleccionada en Salones y Mesas)."
            : $"Cuenta simulada recibida desde Salones y Mesas · mesa {c.CodigoMesa}.";

        var comensales = c.CantidadComensales > 0 ? $" · {c.CantidadPedidos} pedidos · {c.CantidadComensales} comensales" : string.Empty;
        TxtCuentaTitulo.Text = $"{c.CodigoMesa} · {c.SalonNombre}{comensales}";
        TxtRef.Text = $"Mesa {c.CodigoMesa} · {c.SalonNombre}";

        GridPedidos.ItemsSource = c.Pedidos.Count > 0
            ? c.Pedidos.Select(p => new FilaPedidoCuenta(
                p.Codigo,
                p.Comensal,
                Moneda(p.Importe),
                Moneda(p.Pagado),
                Moneda(p.SaldoPendiente),
                !p.PuedeSeleccionarseParaCobro ? "Pagado · Excluido" : p.EstaSeleccionadoParaCobro ? "Seleccionado" : "No seleccionado")).ToList()
            : new List<FilaPedidoCuenta>
            {
                new("—", "Sin pedidos individuales", Moneda(c.ConsumoTotal), Moneda(c.Pagado), Moneda(c.SaldoPendiente),
                    c.EsCuentaCompletaSinDesglose ? "Cuenta completa · Seleccionada" : "Sin saldo")
            };

        TxtConsumo.Text = $"Consumo total: {Moneda(c.ConsumoTotal)}";
        TxtPagado.Text = $"Pagado: {Moneda(c.Pagado)}";
        TxtPendiente.Text = $"Saldo pendiente: {Moneda(c.SaldoPendiente)}";
        TxtSeleccionado.Text = Moneda(c.ImporteSeleccionado);
        TxtSeleccionDetalle.Text = c.Pedidos.Count == 0
            ? (c.EsCuentaCompletaSinDesglose
                ? $"{SalonesMesasSimulacion.IndicadorCuentaCompletaSinDesglose}: se selecciona automáticamente el saldo pendiente completo."
                : $"{SalonesMesasSimulacion.IndicadorSinSaldoPendiente}: no hay importe seleccionado para cobrar.")
            : c.PedidosSeleccionados.Count == 0
                ? "Ningún pedido seleccionado para cobrar."
                : $"Pedidos seleccionados: {string.Join(", ", c.PedidosSeleccionados)}.";
        TxtAlerta.Text = c.Pedidos.Any(p => !p.PuedeSeleccionarseParaCobro)
            ? "Los pedidos pagados quedan excluidos del cobro."
            : string.Empty;
    }

    private void SimularConciliacion_Click(object sender, RoutedEventArgs e)
    {
        TxtEstado.Text = $"Demo: cuenta de {Cuenta.CodigoMesa} marcada para revisión previa por {Moneda(Cuenta.ImporteSeleccionado)} (simulación, sin alterar caja).";
    }

    private void BtnCerrar_Click(object sender, RoutedEventArgs e) => Close();

    private static string Moneda(decimal valor) => $"S/ {valor:0.00}";
}
