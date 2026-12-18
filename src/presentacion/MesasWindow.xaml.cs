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
        decimal Consumo)
    {
        public string EtiquetaMesa => $"Mesa {Numero:00}";
        public string CapacidadTexto => $"Capacidad: {Capacidad} personas";
        public string DetalleQr => QrActivo ? "QR de mesa: activo (simulado)" : "QR de mesa: inactivo";
        public string ConsumoTexto => Consumo > 0 ? $"S/ {Consumo:0.00}" : "Sin consumo";

        public Brush BordeEstado => Estado switch
        {
            "Libre" => CrearBrush("#22C55E"),
            "Ocupada" => CrearBrush("#DC2626"),
            "QR activo" => CrearBrush("#2563EB"),
            "Por cobrar" => CrearBrush("#D97706"),
            _ => CrearBrush("#D1D5DB")
        };

        public Brush FondoEstado => Estado switch
        {
            "Libre" => CrearBrush("#DCFCE7"),
            "Ocupada" => CrearBrush("#FEE2E2"),
            "QR activo" => CrearBrush("#DBEAFE"),
            "Por cobrar" => CrearBrush("#FEF3C7"),
            _ => CrearBrush("#F3F4F6")
        };

        public Brush TextoEstado => Estado switch
        {
            "Libre" => CrearBrush("#166534"),
            "Ocupada" => CrearBrush("#991B1B"),
            "QR activo" => CrearBrush("#1E40AF"),
            "Por cobrar" => CrearBrush("#92400E"),
            _ => CrearBrush("#374151")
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

        _mesas =
        [
            new(1, "Salón Principal", 4, "Libre", false, 0m),
            new(2, "Salón Principal", 4, "Ocupada", true, 84.50m),
            new(3, "Salón Principal", 2, "QR activo", true, 26.00m),
            new(4, "Salón Principal", 6, "Por cobrar", true, 142.00m),
            new(5, "Terraza", 4, "Libre", false, 0m),
            new(6, "Terraza", 2, "Ocupada", true, 52.00m),
            new(7, "Terraza", 4, "QR activo", true, 38.00m),
            new(8, "Segundo Piso", 6, "Libre", false, 0m),
            new(9, "Segundo Piso", 4, "Por cobrar", true, 96.50m),
            new(10, "Segundo Piso", 8, "Ocupada", true, 210.00m)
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
                $"Seleccionada: {mesa.EtiquetaMesa} ({mesa.SalonNombre}) · Estado: {mesa.Estado} · {mesa.ConsumoTexto} [Datos ficticios]";
        }
    }

    private void BtnCerrar_Click(object sender, RoutedEventArgs e) => Close();
}

