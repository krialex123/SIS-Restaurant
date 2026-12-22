using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PosCafeteria.Dominio.Contratos;

namespace CafeDeMamaOliPOS;

public partial class AnulacionesWindow : Window
{
    private readonly IAnulacionLocalServicio _servicio;
    private readonly ISesionLocalServicio _auth;
    private readonly SesionUsuarioDto _sesion;
    private bool _ocupado;
    public AnulacionesWindow(IAnulacionLocalServicio servicio, ISesionLocalServicio auth, SesionUsuarioDto sesion)
    {
        _servicio = servicio; _auth = auth; _sesion = sesion;
        InitializeComponent();
        // Ajuste al área de trabajo del monitor (barra de tareas y escalado); permite redimensionar.
        Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight);
        Loaded += async (_, _) => await ActualizarAsync();
    }
    private void EstadoControles()
    {
        if (AnularButton is null) return;
        var v = VentasGrid.SelectedItem as VentaAnulacionVista;
        bool habilitado = !_ocupado && v?.Anulable == true;
        ActualizarButton.IsEnabled = VentasGrid.IsEnabled = !_ocupado;
        MotivoText.IsEnabled = ClaveText.IsEnabled = AnularButton.IsEnabled = habilitado;
        ExternoCheck.IsEnabled = ReferenciaText.IsEnabled = habilitado && v?.Metodo != "Efectivo";
        SeleccionText.Text = v is null ? "Seleccione una venta" : $"{v.Comprobante} | S/ {v.Total:F2} | {(v.Anulable ? "Disponible para anulación" : "Solo consulta")}";
    }
    private void Seleccion_Click(object sender, SelectionChangedEventArgs e)
    {
        if (AnularButton is null) return;
        ClaveText.Clear(); ExternoCheck.IsChecked = false; ReferenciaText.Clear(); MotivoText.Clear(); EstadoControles();
    }
    private async Task RecargarAsync()
    {
        VentasGrid.ItemsSource = null;
        var r = await _servicio.ConsultarAsync(_sesion);
        if (!r.Exitoso) EstadoText.Text = r.Error?.Mensaje ?? "No se pudo consultar.";
        else VentasGrid.ItemsSource = r.Valor;
    }
    private async Task ActualizarAsync()
    {
        if (_ocupado) return;
        _ocupado = true; EstadoControles();
        try { EstadoText.Text = ""; await RecargarAsync(); }
        catch (Exception ex) { EstadoText.Text = ex.Message; }
        finally { _ocupado = false; EstadoControles(); }
    }
    private async void Actualizar_Click(object sender, RoutedEventArgs e) => await ActualizarAsync();
    private async void Anular_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || VentasGrid.SelectedItem is not VentaAnulacionVista { Anulable: true } v) return;
        var motivo = MotivoText.Text.Trim(); var clave = ClaveText.Password; var referencia = ReferenciaText.Text.Trim(); bool externo = ExternoCheck.IsChecked == true;
        ClaveText.Clear();
        if (motivo.Length == 0 || clave.Length == 0 || (v.Metodo != "Efectivo" && (!externo || referencia.Length == 0))) { EstadoText.Text = "Complete motivo, contraseña y, para pagos digitales, confirmación y referencia externa."; return; }
        if (MessageBox.Show($"¿Registrar la anulación y reembolso de S/ {v.Total:F2} de {v.Comprobante}? No se borrará el comprobante.", "Confirmar anulación", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _ocupado = true; EstadoControles();
        try
        {
            var autorizacion = await _auth.ReautenticarAdminAsync(new CredencialesReautenticacion(_sesion.NombreUsuario, clave, "ANULAR_VENTA", v.VentaId.ToString(), v.Total, motivo));
            if (!autorizacion.Exitoso || autorizacion.Valor is null) { EstadoText.Text = autorizacion.Error?.Mensaje ?? "Autorización rechazada."; return; }
            var r = await _servicio.AnularAsync(new AnularVentaRequest(Guid.NewGuid(), v.VentaId, v.TurnoId, autorizacion.Valor, externo), _sesion, referencia);
            EstadoText.Text = r.Exitoso ? "Anulación registrada en SQLite. Se conserva el comprobante histórico." : r.Error?.Mensaje ?? "Anulación rechazada.";
            await RecargarAsync();
        }
        catch (Exception ex) { EstadoText.Text = "Verifique historial antes de reintentar: " + ex.Message; VentasGrid.ItemsSource = null; }
        finally { _ocupado = false; EstadoControles(); }
    }
    protected override void OnClosing(CancelEventArgs e) { if (_ocupado) e.Cancel = true; base.OnClosing(e); }
    private void Cerrar_Click(object sender, RoutedEventArgs e) { if (!_ocupado) Close(); }
}
