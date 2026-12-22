using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PosCafeteria.Dominio.Contratos;

namespace CafeDeMamaOliPOS;

public partial class InventoryWindow : Window
{
    private readonly ICatalogoServicio _catalogo;
    private readonly IInventarioServicio _inventario;
    private readonly SesionUsuarioDto _sesion;
    private bool _busy;

    public InventoryWindow(ICatalogoServicio catalogo, IInventarioServicio inventario, SesionUsuarioDto sesion)
    {
        _catalogo = catalogo ?? throw new ArgumentNullException(nameof(catalogo));
        _inventario = inventario ?? throw new ArgumentNullException(nameof(inventario));
        _sesion = sesion ?? throw new ArgumentNullException(nameof(sesion));
        if (_sesion.Rol != "Administrador") throw new UnauthorizedAccessException("Se requiere un administrador.");
        InitializeComponent();
        // Ajuste al área de trabajo del monitor (barra de tareas y escalado); permite redimensionar.
        Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight);
        Loaded += async (_, _) => await RefreshAsync();
    }

    private void SetBusy(bool value)
    {
        _busy = value;
        RefreshButton.IsEnabled = !value;
        CloseButton.IsEnabled = !value;
        ProductsGrid.IsEnabled = !value;
        MovementType.IsEnabled = !value;
        QuantityText.IsEnabled = !value;
        ReasonText.IsEnabled = !value;
        SaveButton.IsEnabled = !value && ProductsGrid.SelectedItem is ProductoCatalogoDto;
    }

    private async Task LoadProductsAsync()
    {
        var result = await _catalogo.ConsultarCatalogoAsync(new FiltroCatalogoRequest(null, null, false));
        if (!result.Exitoso || result.Valor is null)
        {
            ProductsGrid.ItemsSource = null;
            StatusText.Text = result.Error?.Mensaje ?? "No se pudo consultar el inventario.";
            return;
        }
        ProductsGrid.ItemsSource = result.Valor;
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        SetBusy(true);
        try { StatusText.Text = ""; await LoadProductsAsync(); }
        catch (Exception ex) { ProductsGrid.ItemsSource = null; StatusText.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    private void ProductsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectionText is null || SaveButton is null) return;
        var producto = ProductsGrid.SelectedItem as ProductoCatalogoDto;
        SelectionText.Text = producto is null ? "Selecciona un producto" : $"{producto.Nombre} · Stock actual: {producto.Stock}";
        SaveButton.IsEnabled = !_busy && producto is not null;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || ProductsGrid.SelectedItem is not ProductoCatalogoDto producto) return;
        if (!int.TryParse(QuantityText.Text, out int cantidad) || cantidad <= 0 || string.IsNullOrWhiteSpace(ReasonText.Text))
        { StatusText.Text = "Ingresa una cantidad entera positiva y el motivo."; return; }
        string tipo = MovementType.SelectedIndex == 0 ? "Entrada" : "Salida";
        if (MessageBox.Show($"¿Registrar {tipo.ToLowerInvariant()} de {cantidad} unidades de {producto.Nombre}?", "Inventario", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        SetBusy(true);
        try
        {
            var result = await _inventario.RegistrarMovimientoStockAsync(new MovimientoStockRequest(producto.Id, tipo, cantidad, ReasonText.Text.Trim(), _sesion.UsuarioId, _sesion.SesionId));
            if (!result.Exitoso) { StatusText.Text = result.Error?.Mensaje ?? "Movimiento rechazado."; return; }
            QuantityText.Clear(); ReasonText.Clear();
            StatusText.Text = "Movimiento registrado.";
            await LoadProductsAsync();
        }
        catch (Exception ex) { StatusText.Text = "No se pudo completar la operación. Actualiza el inventario antes de reintentar: " + ex.Message; }
        finally { SetBusy(false); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    protected override void OnClosing(CancelEventArgs e) { if (_busy) e.Cancel = true; base.OnClosing(e); }
}
