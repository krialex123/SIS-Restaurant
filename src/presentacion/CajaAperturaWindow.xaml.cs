using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PosCafeteria.Dominio.Contratos;

namespace CafeDeMamaOliPOS;

public partial class CajaAperturaWindow : Window
{
    private readonly IAperturaCajaServicio _caja;
    private readonly SesionUsuarioDto _sesion;
    private bool _ocupado;
    private bool _puedeAbrir;
    private ArqueoCajaDto? _vista;

    public CajaAperturaWindow(IAperturaCajaServicio caja, SesionUsuarioDto sesion)
    {
        _caja = caja;
        _sesion = sesion;
        InitializeComponent();
        // Ajuste al área de trabajo del monitor (barra de tareas y escalado); permite redimensionar.
        Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight);
        Loaded += async (_, _) => await ActualizarAsync();
    }

    private static bool MontoValido(string texto, out decimal monto)
    {
        monto = 0;
        return Regex.IsMatch(texto.Trim(), @"^[0-9]+([.,][0-9]{1,2})?$") &&
            decimal.TryParse(texto.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out monto);
    }

    private void Ocupado(bool value)
    {
        _ocupado = value;
        ActualizarButton.IsEnabled = !value;
        AbrirButton.IsEnabled = MontoText.IsEnabled = !value && _puedeAbrir;
        bool puedeOperar = !value && _vista?.PuedeOperar == true;
        TipoText.IsEnabled = MovimientoMontoText.IsEnabled = MotivoText.IsEnabled = MovimientoButton.IsEnabled = ContadoText.IsEnabled = CierreButton.IsEnabled = puedeOperar;
    }

    private async Task ConsultarAsync()
    {
        _puedeAbrir = false;
        _vista = null;
        MovimientosGrid.ItemsSource = null;
        ResumenText.Text = "Sin datos de arqueo";
        EsperadoText.Text = DiferenciaText.Text = "";
        var resultado = await _caja.ConsultarArqueoAsync(_sesion);
        if (!resultado.Exitoso)
        { TurnoText.Text = resultado.Error?.Mensaje ?? "No se pudo consultar el turno."; return; }
        _vista = resultado.Valor;
        _puedeAbrir = _vista is null || _vista.FechaCierreUtc.HasValue;
        if (_vista is not { } v) { TurnoText.Text = "No hay turno abierto."; return; }
        TurnoText.Text = $"Turno #{v.TurnoId} {(v.FechaCierreUtc.HasValue ? "cerrado (último turno)" : "abierto")} | Usuario ID: {v.UsuarioId}\nApertura: {v.FechaAperturaUtc.AddHours(-5):dd/MM/yyyy HH:mm}";
        ResumenText.Text = $"Fondo inicial: S/ {v.FondoInicial:F2}     Ingresos: S/ {v.Ingresos:F2}     Egresos: S/ {v.Egresos:F2}\nCobros netos en efectivo: S/ {v.VentasEfectivo:F2}     Yape/Plin neto: S/ {v.YapePlin:F2}     Tarjeta neto: S/ {v.Tarjeta:F2}\nLos pagos digitales no forman parte del efectivo de gaveta.";
        EsperadoText.Text = $"Efectivo esperado: S/ {v.Esperado:F2}";
        MovimientosGrid.ItemsSource = v.Movimientos.Select(m => new
        { FechaPeru = m.FechaUtc.AddHours(-5), m.Tipo, m.Origen, m.Concepto, m.Monto }).ToList();
        ContadoText.Text = "";
        if (v.FechaCierreUtc.HasValue)
            DiferenciaText.Text = $"Cierre: {v.FechaCierreUtc.Value.AddHours(-5):dd/MM/yyyy HH:mm} | Contado: S/ {v.Contado:F2} | Diferencia: S/ {v.Diferencia:F2}";
    }

    private async Task ActualizarAsync()
    {
        if (_ocupado) return;
        Ocupado(true);
        try { EstadoText.Text = ""; await ConsultarAsync(); }
        catch (Exception ex) { _puedeAbrir = false; _vista = null; EstadoText.Text = ex.Message; }
        finally { Ocupado(false); }
    }

    private async void Actualizar_Click(object sender, RoutedEventArgs e) => await ActualizarAsync();

    private async void Abrir_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || !_puedeAbrir) return;
        if (!MontoValido(MontoText.Text, out decimal monto)) { EstadoText.Text = "Ingresa un monto no negativo con hasta dos decimales."; return; }
        if (MessageBox.Show($"¿Abrir turno con S/ {monto:F2}?", "Caja", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Ocupado(true);
        _puedeAbrir = false;
        try
        {
            var resultado = await _caja.AbrirTurnoAsync(new AbrirTurnoRequest(_sesion.UsuarioId, monto), _sesion);
            EstadoText.Text = resultado.Exitoso ? "Turno registrado en SQLite." : resultado.Error?.Mensaje ?? "Apertura rechazada.";
            await ConsultarAsync();
        }
        catch (Exception ex) { _vista = null; EstadoText.Text = "Actualiza antes de reintentar: " + ex.Message; }
        finally { Ocupado(false); }
    }

    private async void Movimiento_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _vista is not { PuedeOperar: true } v) return;
        string tipo = (TipoText.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
        string motivo = MotivoText.Text.Trim();
        if (!MontoValido(MovimientoMontoText.Text, out decimal monto) || monto <= 0 || motivo.Length == 0)
        { EstadoText.Text = "Completa el monto positivo y el motivo."; return; }
        if (MessageBox.Show($"¿Registrar {tipo} de S/ {monto:F2}?", "Caja", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Ocupado(true);
        _vista = null;
        try
        {
            var resultado = await _caja.RegistrarMovimientoCajaAsync(new RegistrarMovimientoCajaRequest(v.TurnoId, _sesion.UsuarioId, tipo, monto, motivo), _sesion);
            EstadoText.Text = resultado.Exitoso ? "Movimiento registrado en SQLite." : resultado.Error?.Mensaje ?? "Movimiento rechazado.";
            // Ante un error de persistencia se exige actualización manual antes de repetir.
            if (resultado.Exitoso || resultado.Error?.Codigo != CodigosErrorPos.EstadoInvalido)
            {
                if (resultado.Exitoso) { MovimientoMontoText.Clear(); MotivoText.Clear(); }
                await ConsultarAsync();
            }
        }
        catch (Exception ex) { _vista = null; EstadoText.Text = "Actualiza antes de reintentar: " + ex.Message; }
        finally { Ocupado(false); }
    }

    private void Contado_Changed(object sender, TextChangedEventArgs e)
    {
        if (DiferenciaText is null || _vista is not { PuedeOperar: true } v) return;
        if (EstadoText.Text == "Ingresa el efectivo contado.") EstadoText.Text = "";
        DiferenciaText.Text = MontoValido(ContadoText.Text, out decimal contado) ? $"Diferencia (contado - esperado): S/ {contado - v.Esperado:F2}" : "";
    }

    private async void CerrarTurno_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _vista is not { PuedeOperar: true } v) return;
        if (!MontoValido(ContadoText.Text, out decimal contado)) { EstadoText.Text = "Ingresa el efectivo contado."; return; }
        if (MessageBox.Show($"¿Cerrar definitivamente el turno #{v.TurnoId}?\nEsperado: S/ {v.Esperado:F2}\nContado: S/ {contado:F2}\nDiferencia: S/ {contado - v.Esperado:F2}", "Confirmar cierre", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Ocupado(true);
        _vista = null;
        try
        {
            var resultado = await _caja.CerrarTurnoAsync(new CerrarTurnoRequest(v.TurnoId, _sesion.UsuarioId, contado), v, _sesion);
            EstadoText.Text = resultado.Exitoso ? "Cierre registrado en SQLite." : resultado.Error?.Mensaje ?? "Cierre rechazado.";
            await ConsultarAsync();
        }
        catch (Exception ex) { _vista = null; EstadoText.Text = "Actualiza antes de reintentar: " + ex.Message; }
        finally { Ocupado(false); }
    }

    private void Cerrar_Click(object sender, RoutedEventArgs e) { if (!_ocupado) Close(); }
    protected override void OnClosing(CancelEventArgs e) { if (_ocupado) e.Cancel = true; base.OnClosing(e); }
}
