using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace CafeDeMamaOliPOS.Bocetos;

public partial class CajaBocetoWindow : Window
{
    public sealed record CuentaPendienteDemo(string Origen, string Referencia, string EstadoSync, decimal Total, bool RequiereRevision)
    {
        public string TotalTexto => $"S/ {Total:0.00}";
    }

    private readonly List<CuentaPendienteDemo> _cuentas =
    [
        new("Local", "Venta #2 · Público General", "Local OK", 0.00m, false),
        new("Mesa", "Mesa 02 · Salón Principal", "Pendiente sync", 84.50m, true),
        new("QR", "QR-M03 · Sesión activa", "Por confirmar", 26.00m, true)
    ];

    public CajaBocetoWindow()
    {
        InitializeComponent();
        GridCuentas.ItemsSource = _cuentas;
        GridCuentas.SelectedIndex = 0;
    }

    private void GridCuentas_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridCuentas.SelectedItem is not CuentaPendienteDemo c) return;
        var baseNeto = c.Total / 1.18m;
        var igv = c.Total - baseNeto;
        TxtRef.Text = $"{c.Origen} · {c.Referencia}";
        TxtSubtotal.Text = $"Subtotal: S/ {baseNeto:0.00}";
        TxtIgv.Text = $"IGV (18%): S/ {igv:0.00}";
        TxtTotal.Text = $"Total: S/ {c.Total:0.00}";
        TxtAlerta.Text = c.RequiereRevision ? "Aviso: verificar cierre de cuenta/QR antes de emitir comprobante." : string.Empty;
    }

    private void SimularConciliacion_Click(object sender, RoutedEventArgs e)
    {
        if (GridCuentas.SelectedItem is CuentaPendienteDemo c)
            TxtEstado.Text = $"Demo: {c.Referencia} marcada para revisión previa (simulación, sin alterar caja).";
    }

    private void BtnCerrar_Click(object sender, RoutedEventArgs e) => Close();
}