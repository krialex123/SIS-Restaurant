using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CafeDeMamaOliPOS.Bocetos;

public partial class CatalogoBocetoWindow : Window
{
    public sealed record ItemCatalogoDemo(
        string Codigo,
        string Nombre,
        string Categoria,
        decimal Precio,
        string Estado,
        bool PermiteAgregar,
        string DetalleSync,
        string BadgeFondo,
        string BadgeTexto)
    {
        public string PrecioTexto => $"S/ {Precio:0.00}";
    }

    private readonly List<ItemCatalogoDemo> _items =
    [
        new("CAT-01", "Café Pasado", "Bebidas", 5.00m, "Disponible", true, "Stock local: 24 · Sincronizado", "#DCFCE7", "#166534"),
        new("CAT-02", "Sándwich Mixto", "Carta", 8.00m, "Disponible", true, "Stock local: 12 · Sincronizado", "#DCFCE7", "#166534"),
        new("CAT-03", "Torta de Chocolate", "Postres", 11.50m, "Agotado", false, "Sin stock en sucursal", "#FEF3C7", "#92400E"),
        new("CAT-04", "Combo QR Ejecutivo", "Promos", 18.00m, "Bloqueado", false, "Pendiente de validar tarifa en API", "#F1F5F9", "#475569")
    ];

    private string _filtroActual = "Todos";

    public CatalogoBocetoWindow()
    {
        InitializeComponent();
        // Ajuste al área de trabajo del monitor (barra de tareas y escalado); permite redimensionar.
        Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight);
        AplicarFiltros();
    }

    private void Filtro_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string filtro)
        {
            _filtroActual = filtro;
            AplicarFiltros();
        }
    }

    private void TxtBuscar_TextChanged(object sender, TextChangedEventArgs e) => AplicarFiltros();

    private void AplicarFiltros()
    {
        var q = (TxtBuscar.Text ?? string.Empty).Trim().ToLowerInvariant();
        var filtrados = _items.Where(x =>
            (_filtroActual == "Todos" || x.Estado == _filtroActual) &&
            (string.IsNullOrEmpty(q) || x.Nombre.ToLowerInvariant().Contains(q) || x.Categoria.ToLowerInvariant().Contains(q))).ToList();

        ListaProductos.ItemsSource = filtrados;
        TxtResumen.Text = $"Mostrando {filtrados.Count} de {_items.Count} ítems · Filtro: {_filtroActual}";
    }

    private void AgregarDemo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCatalogoDemo item })
            TxtResumen.Text = $"Demo: se habilitaría agregar {item.Codigo} - {item.Nombre} ({item.PrecioTexto}) al carrito.";
    }

    private void BtnCerrar_Click(object sender, RoutedEventArgs e) => Close();
}