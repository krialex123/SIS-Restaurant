using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeDeMamaOliPOS.Bocetos;
using CafeDeMamaOliPOS.Modelos;

namespace CafeDeMamaOliPOS;

public partial class MesasWindow : Window
{
    private readonly List<MesaPrototipo> _mesas;
    private readonly List<string> _salones;
    private string _salonSeleccionado = "Todos";
    private string _estadoSeleccionado = "Todos";

    public MesasWindow()
    {
        InitializeComponent();

        _mesas = SalonesMesasSimulacion.CrearMesasDemo();
        _salones = ["Todos", .. _mesas.Select(m => m.SalonNombre).Distinct()];

        RenderizarFiltros();
        AplicarFiltro("Todos");

        var mesaEjemplo = _mesas.FirstOrDefault(m => m.EtiquetaMesa == "M-04") ?? _mesas.FirstOrDefault();
        if (mesaEjemplo is not null)
            MostrarDetalleMesa(mesaEjemplo);
    }

    private void RenderizarFiltros()
    {
        PanelFiltrosSalon.Children.Clear();
        var estiloNormal = (Style)FindResource("FiltroSalonBtn");
        var estiloActivo = (Style)FindResource("FiltroSalonBtnActivo");

        foreach (var salon in _salones)
        {
            var btn = new Button
            {
                Content = salon,
                Tag = salon,
                Style = salon == _salonSeleccionado ? estiloActivo : estiloNormal
            };
            btn.Click += BtnFiltroSalon_Click;
            PanelFiltrosSalon.Children.Add(btn);
        }

        if (FindName("CmbFiltroEstado") is ComboBox cmbEstado && cmbEstado.Items.Count == 0)
        {
            foreach (var estado in SalonesMesasSimulacion.FiltrosEstado)
                cmbEstado.Items.Add(estado);
            cmbEstado.SelectedItem = _estadoSeleccionado;
            cmbEstado.SelectionChanged += CmbFiltroEstado_SelectionChanged;
        }
    }

    private void CmbFiltroEstado_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: string estado })
        {
            _estadoSeleccionado = estado;
            AplicarFiltro(_salonSeleccionado);
        }
    }

    private void AplicarFiltro(string salon)
    {
        _salonSeleccionado = salon;

        var filtradas = SalonesMesasSimulacion.FiltrarMesas(_mesas, salon, _estadoSeleccionado);

        ListaMesas.ItemsSource = filtradas;
        TxtResumen.Text = $"Mostrando {filtradas.Count} de {_mesas.Count} mesas · Salón: {salon} · Estado: {_estadoSeleccionado} (Simulación)";
        RenderizarFiltros();
    }

    private void BtnFiltroSalon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string salon })
            AplicarFiltro(salon);
    }

    private void BtnSeleccionarMesa_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MesaPrototipo mesa })
            MostrarDetalleMesa(mesa);
    }

    private void MostrarDetalleMesa(MesaPrototipo mesa)
    {
        TxtSeleccion.Text = mesa.ResumenSeleccionSimulacion;
        TxtDetalleTitulo.Text = $"{mesa.EtiquetaMesa} · {mesa.Capacidad} pers.";
        TxtDetalleSalon.Text = $"{mesa.SalonNombre} · Vista de demostración (Simulación)";

        BdrDetalleOcupacion.Background = CrearBrush(mesa.FondoEstadoHex);
        TxtDetalleOcupacion.Foreground = CrearBrush(mesa.TextoEstadoHex);
        TxtDetalleOcupacion.Text = mesa.EtiquetaOcupacion;

        BdrDetalleQr.Background = CrearBrush(mesa.QrBadgeFondoHex);
        TxtDetalleQr.Foreground = CrearBrush(mesa.QrBadgeTextoHex);
        TxtDetalleQr.Text = mesa.EtiquetaQr;

        BdrDetallePrep.Background = CrearBrush(mesa.PrepBadgeFondoHex);
        TxtDetallePrep.Foreground = CrearBrush(mesa.PrepBadgeTextoHex);
        TxtDetallePrep.Text = mesa.EtiquetaPreparacion;

        BdrDetallePago.Background = CrearBrush(mesa.PagoBadgeFondoHex);
        TxtDetallePago.Foreground = CrearBrush(mesa.PagoBadgeTextoHex);
        TxtDetallePago.Text = mesa.EtiquetaPago;

        TxtDetalleConsumo.Text = $"S/ {mesa.TotalConsumoEfectivo:0.00}";
        TxtDetallePagado.Text = mesa.TotalPagadoTexto;
        TxtDetallePendiente.Text = mesa.SaldoPendienteTexto;

        ListaPedidosDetalle.ItemsSource = mesa.PedidosEfectivos;
        TxtSinPedidos.Visibility = mesa.TienePedidosIndividuales ? Visibility.Collapsed : Visibility.Visible;
        TxtTituloPedidos.Text = mesa.TienePedidosIndividuales
            ? $"Pedidos individuales ({mesa.PedidosEfectivos.Count} pedidos · {mesa.CantidadComensales} comensales)"
            : "Pedidos individuales por comensal";
    }

    private void BtnAbrirBocetoCaja_Click(object sender, RoutedEventArgs e)
    {
        var ventana = new CajaBocetoWindow { Owner = this };
        ventana.ShowDialog();
    }

    private void BtnAbrirBocetoCatalogo_Click(object sender, RoutedEventArgs e)
    {
        var ventana = new CatalogoBocetoWindow { Owner = this };
        ventana.ShowDialog();
    }

    private void BtnCerrar_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static Brush CrearBrush(string hex) =>
        (SolidColorBrush)new BrushConverter().ConvertFrom(hex)!;
}
