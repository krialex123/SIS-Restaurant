using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CafeDeMamaOliPOS;

public partial class MesasWindow : Window
{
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

        public string EtiquetaOcupacion => $"Ocupación: {Estado}";

        public string EtiquetaQr => $"QR: {(QrActivo ? EstadoQr : "Inactivo")}";

        public string EtiquetaPreparacion => $"Prep: {EstadoPreparacion}";

        public string EtiquetaPago => $"Pago: {EstadoPago}";

        public string DetalleQr
        {
            get
            {
                var qr = QrActivo ? "QR activo" : "QR inactivo";
                return string.IsNullOrWhiteSpace(IndicadorOperativo)
                    ? $"Mesa · {qr}"
                    : $"{IndicadorOperativo} · {qr}";
            }
        }

        public string ConsumoTexto => Consumo > 0 ? $"S/ {Consumo:0.00}" : "Sin consumo";

        public IReadOnlyList<PedidoComensalDemo> PedidosEfectivos => Pedidos ?? Array.Empty<PedidoComensalDemo>();

        public string ResumenSeleccionSimulacion
        {
            get
            {
                if (PedidosEfectivos.Count == 0)
                    return $"Seleccionada: {EtiquetaMesa} ({SalonNombre}) · {EtiquetaOcupacion} · {EtiquetaQr} · {EtiquetaPreparacion} · {EtiquetaPago} · {ConsumoTexto} (Simulación)";

                var saldoSeleccionable = PedidosEfectivos.Where(p => p.SeleccionableParaCobro).Sum(p => p.Saldo);
                var excluidos = PedidosEfectivos.Count(p => !p.SeleccionableParaCobro);
                return $"Seleccionada: {EtiquetaMesa} ({SalonNombre}) · {EtiquetaPreparacion} · {EtiquetaPago} · Saldo cobrable: S/ {saldoSeleccionable:0.00} · Excluidos (pagados): {excluidos} (Simulación)";
            }
        }

        public Brush BordeEstado => Estado switch
        {
            "Disponible" or "Libre" => CrearBrush("#15803D"),
            "Ocupada" => CrearBrush("#8B1E1E"),
            "Reservada" => CrearBrush("#1D4ED8"),
            "Fuera de servicio" => CrearBrush("#475569"),
            "QR activo" => CrearBrush("#2563EB"),
            "Por cobrar" => CrearBrush("#B45309"),
            _ => CrearBrush("#CBD5E1")
        };

        public Brush FondoEstado => Estado switch
        {
            "Disponible" or "Libre" => CrearBrush("#DCFCE7"),
            "Ocupada" => CrearBrush("#FEE2E2"),
            "Reservada" => CrearBrush("#DBEAFE"),
            "Fuera de servicio" => CrearBrush("#E2E8F0"),
            "QR activo" => CrearBrush("#DBEAFE"),
            "Por cobrar" => CrearBrush("#FEF3C7"),
            _ => CrearBrush("#F1F5F9")
        };

        public Brush TextoEstado => Estado switch
        {
            "Disponible" or "Libre" => CrearBrush("#166534"),
            "Ocupada" => CrearBrush("#8B1E1E"),
            "Reservada" => CrearBrush("#1E40AF"),
            "Fuera de servicio" => CrearBrush("#334155"),
            "QR activo" => CrearBrush("#1E40AF"),
            "Por cobrar" => CrearBrush("#92400E"),
            _ => CrearBrush("#0F172A")
        };

        private static Brush CrearBrush(string hex) =>
            (SolidColorBrush)new BrushConverter().ConvertFrom(hex)!;
    }

    public static IReadOnlyList<PedidoComensalDemo> CrearEjemploCuatroComensales() =>
    [
        new("P-101", "Comensal 1 (Ana)", "Entrada + Bebida", 32.00m, 32.00m, true),
        new("P-104", "Comensal 1 (Ana)", "Fondo principal", 48.00m, 0.00m, false),
        new("P-102", "Comensal 2 (Luis)", "Plato + Refresco", 40.00m, 0.00m, false),
        new("P-103", "Comensal 3 (Carla)", "Menú ejecutivo", 28.00m, 14.00m, false),
        new("P-105", "Comensal 4 (Diego)", "Plato a la carta", 54.00m, 0.00m, false)
    ];

    private readonly List<MesaPrototipo> _mesas;
    private readonly List<string> _salones;
    private string _salonSeleccionado = "Todos";
    private string _estadoSeleccionado = "Todos";

    public MesasWindow()
    {
        InitializeComponent();

        const string salonExtenso = "Salón Panorámico de Eventos y Grupos";
        var pedidosCuatroComensales = CrearEjemploCuatroComensales();

        _mesas =
        [
            new(1, "Salón Principal", 4, "Disponible", false, 0m, "M-01", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(2, "Salón Principal", 4, "Ocupada", true, 84.50m, "M-02", "En preparación", "Activo", "En preparación", "Pend. cobro"),
            new(3, "Salón Principal", 2, "Ocupada", true, 26.00m, "M-03", "Pend. aceptación", "Por confirmar", "Pend. aceptación", "Pend. cobro"),
            new(4, "Salón Principal", 6, "Ocupada", true, 202.00m, "M-04", "En preparación", "Activo", "En preparación", "Pago parcial", pedidosCuatroComensales),
            new(5, "Terraza", 4, "Disponible", false, 0m, "T-05", null, "Inactivo", "Sin pedido", "Pagado"),
            new(6, "Terraza", 2, "Ocupada", true, 52.00m, "T-06", "Listo", "Activo", "Listo", "Pend. cobro"),
            new(7, "Terraza", 4, "Reservada", false, 0m, "T-10", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(8, "Segundo Piso", 6, "Fuera de servicio", false, 0m, "P2-08", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(9, salonExtenso, 8, "Ocupada", true, 315.00m, "VIP-1", "Pend. cobro", "Activo", "Listo", "Pend. cobro"),
            new(10, salonExtenso, 6, "Reservada", true, 0m, "VIP-2", "Pend. aceptación", "Por confirmar", "Pend. aceptación", "Sin consumo"),
            new(11, salonExtenso, 10, "Disponible", false, 0m, "VIP-10", null, "Inactivo", "Sin pedido", "Sin consumo"),
            new(12, "Segundo Piso", 4, "Ocupada", true, 96.50m, "P2-12", "En preparación", "Activo", "En preparación", "Pend. cobro")
        ];

        _salones = ["Todos", .. _mesas.Select(m => m.SalonNombre).Distinct()];

        RenderizarFiltros();
        AplicarFiltro("Todos");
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
            foreach (var estado in new[] { "Todos", "Disponible", "Ocupada", "Reservada", "Fuera de servicio", "QR activo", "En preparación", "Pend. cobro", "Pago parcial", "Pagado" })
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

        var filtradas = _mesas.Where(m =>
            (salon == "Todos" || m.SalonNombre == salon) &&
            (_estadoSeleccionado == "Todos" ||
             m.Estado.Equals(_estadoSeleccionado, StringComparison.OrdinalIgnoreCase) ||
             (_estadoSeleccionado == "QR activo" && m.QrActivo) ||
             m.EstadoPreparacion.Equals(_estadoSeleccionado, StringComparison.OrdinalIgnoreCase) ||
             m.EstadoPago.Equals(_estadoSeleccionado, StringComparison.OrdinalIgnoreCase))).ToList();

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
            TxtSeleccion.Text = mesa.ResumenSeleccionSimulacion;
    }

    private void BtnCerrar_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}