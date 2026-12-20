using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CafeDeMamaOliPOS;

public partial class MesasWindow : Window
{
    public sealed record MesaPrototipo(
        int Numero,
        string SalonNombre,
        int Capacidad,
        string Estado,
        bool QrActivo,
        decimal Consumo,
        string? CodigoPersonalizado = null,
        string? IndicadorOperativo = null)
    {
        public string EtiquetaMesa => string.IsNullOrWhiteSpace(CodigoPersonalizado)
            ? $"Mesa {Numero:00}"
            : CodigoPersonalizado;

        public string CapacidadTexto => $"Capacidad: {Capacidad} personas";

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

    private readonly List<MesaPrototipo> _mesas;
    private readonly List<string> _salones;
    private string _salonSeleccionado = "Todos";

    public MesasWindow()
    {
        InitializeComponent();

        const string salonExtenso = "Salón Panorámico de Eventos y Grupos";

        _mesas =
        [
            new(1, "Salón Principal", 4, "Disponible", false, 0m, "M-01", null),
            new(2, "Salón Principal", 4, "Ocupada", true, 84.50m, "M-02", "En preparación"),
            new(3, "Salón Principal", 2, "Ocupada", true, 26.00m, "M-03", "Pend. aceptación"),
            new(4, "Salón Principal", 6, "Ocupada", true, 142.00m, "M-04", "Pend. cobro"),
            new(5, "Terraza", 4, "Disponible", false, 0m, "T-05", null),
            new(6, "Terraza", 2, "Ocupada", true, 52.00m, "T-06", "Listo"),
            new(7, "Terraza", 4, "Reservada", false, 0m, "T-10", null),
            new(8, "Segundo Piso", 6, "Fuera de servicio", false, 0m, "P2-08", null),
            new(9, salonExtenso, 8, "Ocupada", true, 315.00m, "VIP-1", "Pend. cobro"),
            new(10, salonExtenso, 6, "Reservada", true, 0m, "VIP-2", "Pend. aceptación"),
            new(11, salonExtenso, 10, "Disponible", false, 0m, "VIP-10", null),
            new(12, "Segundo Piso", 4, "Ocupada", true, 96.50m, "P2-12", "En preparación")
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
    }

    private void AplicarFiltro(string salon)
    {
        _salonSeleccionado = salon;

        var filtradas = salon == "Todos"
            ? _mesas
            : _mesas.Where(m => m.SalonNombre == salon).ToList();

        ListaMesas.ItemsSource = filtradas;
        TxtResumen.Text = $"Mostrando {filtradas.Count} de {_mesas.Count} mesas · Salón: {salon}";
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
        {
            TxtSeleccion.Text =
                $"Seleccionada: {mesa.EtiquetaMesa} ({mesa.SalonNombre}) · Estado: {mesa.Estado} · {mesa.ConsumoTexto}";
        }
    }

    private void BtnCerrar_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}