using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeDeMamaOliPOS.Bocetos;
using CafeDeMamaOliPOS.Modelos;
using CafeDeMamaOliPOS.Utilidades;
using PosCafeteria.Dominio;

namespace CafeDeMamaOliPOS;

public partial class MesasWindow : Window
{
    private readonly List<MesaPrototipo> _mesas;
    private readonly List<MesaSimuladaViewModel> _mesasVista;
    private readonly List<string> _salones;
    private readonly DetalleMesaViewModel _detalle = new();
    private string _salonSeleccionado = "Todos";
    private string _estadoSeleccionado = "Todos";

    public MesasWindow() : this(null)
    {
    }

    /// <param name="tamanoDemo">Tamaño inicial opcional (ancho, alto) para capturas en modo demostración.</param>
    public MesasWindow((double Ancho, double Alto)? tamanoDemo)
    {
        InitializeComponent();

        // Tamaño inicial ajustado al área de trabajo del monitor (respeta barra de tareas y escalado).
        // Con --demo-mesas --tamano WxH se usa ese tamaño, acotado también al área disponible.
        VentanaResponsivaHelper.AplicarAjusteResponsivo(
            this,
            tamanoDemo?.Ancho ?? Width,
            tamanoDemo?.Alto ?? Height,
            MinWidth,
            MinHeight);
        SizeChanged += (_, _) => AdaptarPanelLateral();
        AdaptarPanelLateral();

        // Sincroniza el resumen inferior (TxtSeleccion) con cada cambio de selección, mesa o filtro.
        _detalle.SeleccionCambiada += (_, _) => ActualizarTextosSeleccion();

        _mesas = SalonesMesasSimulacion.CrearMesasDemo();
        _mesasVista = _mesas.Select(m => new MesaSimuladaViewModel(m)).ToList();
        _salones = ["Todos", .. _mesas.Select(m => m.SalonNombre).Distinct()];
        PanelDetalleMesa.DataContext = _detalle;

        RenderizarFiltros();

        var mesaEjemplo = _mesas.FirstOrDefault(m => m.EtiquetaMesa == SalonesMesasSimulacion.MesaCuentaPorDefecto);
        if (mesaEjemplo is not null)
            _detalle.Seleccionar(mesaEjemplo);

        AplicarFiltro("Todos");
    }

    /// <summary>Adapta el ancho del panel lateral al ancho disponible de la ventana.</summary>
    private void AdaptarPanelLateral()
    {
        var (ancho, _) = VentanaResponsivaHelper.TamanoVisible(this);
        if (ancho <= 0 || ColumnaDetalle is null) return;
        ColumnaDetalle.Width = new GridLength(AjusteVentanaResponsiva.CalcularAnchoPanelLateral(ancho, 0.30, 300, 420));
    }

    /// <summary>Interpreta "--tamano 1280x720" (también 1366x768 o 1920x1080). Devuelve null si no se indica o es inválido.</summary>
    public static (double Ancho, double Alto)? LeerTamanoDemo(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (!string.Equals(args[i], "--tamano", StringComparison.OrdinalIgnoreCase)) continue;
            var partes = args[i + 1].ToLowerInvariant().Split('x');
            if (partes.Length == 2 &&
                double.TryParse(partes[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var ancho) &&
                double.TryParse(partes[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var alto) &&
                ancho >= 960 && alto >= 600)
            {
                return (ancho, alto);
            }
        }
        return null;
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
        var codigos = filtradas.Select(m => m.EtiquetaMesa).ToHashSet(StringComparer.OrdinalIgnoreCase);

        ListaMesas.ItemsSource = _mesasVista.Where(v => codigos.Contains(v.EtiquetaMesa)).ToList();
        TxtResumen.Text = $"Mostrando {filtradas.Count} de {_mesas.Count} mesas · Salón: {salon} · Estado: {_estadoSeleccionado} (Simulación)";

        // Estado vacío en el área de tarjetas.
        TxtSinResultados.Visibility = filtradas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Conserva la selección solo si la mesa sigue dentro del resultado filtrado.
        var resultado = SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(filtradas, _detalle.CodigoMesaSeleccionada);
        if (resultado.MesaSeleccionada is null)
        {
            _detalle.Limpiar();
            MostrarDetalleVacio(resultado.Mensaje);
        }
        else
        {
            MostrarDetalleSeleccionado();
        }

        RenderizarFiltros();
    }

    private void BtnFiltroSalon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string salon })
            AplicarFiltro(salon);
    }

    private void BtnSeleccionarMesa_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MesaSimuladaViewModel vista })
        {
            _detalle.Seleccionar(vista.Mesa);
            MostrarDetalleSeleccionado();
        }
    }

    private void BtnDesmarcarTodos_Click(object sender, RoutedEventArgs e)
    {
        _detalle.DesmarcarTodos();
        ActualizarTextosSeleccion();
    }

    private void MostrarDetalleSeleccionado()
    {
        var vista = _detalle.MesaVista;
        if (vista is null) return;
        var mesa = vista.Mesa;

        PanelContenidoDetalle.Visibility = Visibility.Visible;
        PanelSinSeleccion.Visibility = Visibility.Collapsed;

        TxtDetalleTitulo.Text = $"{mesa.EtiquetaMesa} · {mesa.Capacidad} pers.";
        TxtDetalleSalon.Text = $"{mesa.SalonNombre} · Vista de demostración (Simulación)";

        PintarBadge(BdrDetalleOcupacion, TxtDetalleOcupacion, vista.FondoEstadoHex, vista.TextoEstadoHex, vista.EtiquetaOcupacion);
        PintarBadge(BdrDetalleQr, TxtDetalleQr, vista.QrBadgeFondoHex, vista.QrBadgeTextoHex, vista.EtiquetaQr);
        PintarBadge(BdrDetallePrep, TxtDetallePrep, vista.PrepBadgeFondoHex, vista.PrepBadgeTextoHex, vista.EtiquetaPreparacion);
        PintarBadge(BdrDetallePago, TxtDetallePago, vista.PagoBadgeFondoHex, vista.PagoBadgeTextoHex, vista.EtiquetaPago);

        TxtTituloPedidos.Text = mesa.TienePedidosIndividuales
            ? $"Pedidos individuales ({mesa.CantidadPedidos} pedidos · {mesa.CantidadComensales} comensales)"
            : "Pedidos individuales por comensal";
        TxtSinPedidos.Visibility = mesa.TienePedidosIndividuales ? Visibility.Collapsed : Visibility.Visible;
        BtnDesmarcarTodos.Visibility = mesa.TienePedidosIndividuales ? Visibility.Visible : Visibility.Collapsed;

        ActualizarTextosSeleccion();
    }

    private void MostrarDetalleVacio(string mensaje)
    {
        PanelContenidoDetalle.Visibility = Visibility.Collapsed;
        PanelSinSeleccion.Visibility = Visibility.Visible;
        TxtSinSeleccion.Text = mensaje;
        TxtSeleccion.Text = mensaje;
    }

    private void ActualizarTextosSeleccion()
    {
        if (_detalle.HayMesaSeleccionada)
            TxtSeleccion.Text = _detalle.ResumenSeleccionTexto;
    }

    private void BtnAbrirBocetoCaja_Click(object sender, RoutedEventArgs e)
    {
        // Si hay una mesa seleccionada, el boceto de caja recibe esa misma cuenta simulada.
        var cuenta = _detalle.CrearCuentaParaCaja();
        var ventana = new CajaBocetoWindow(cuenta) { Owner = this };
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

    private static void PintarBadge(Border fondo, TextBlock texto, string fondoHex, string textoHex, string contenido)
    {
        fondo.Background = CrearBrush(fondoHex);
        texto.Foreground = CrearBrush(textoHex);
        texto.Text = contenido;
    }

    private static Brush CrearBrush(string hex) =>
        (SolidColorBrush)new BrushConverter().ConvertFrom(hex)!;
}
