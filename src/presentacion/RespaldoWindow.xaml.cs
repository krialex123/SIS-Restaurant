using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;
using PosCafeteria.Dominio.Contratos;

namespace CafeDeMamaOliPOS;

public partial class RespaldoWindow : Window
{
    private readonly IRespaldoLocalServicio _servicio;
    private readonly SesionUsuarioDto _sesion;
    private bool _ocupado;
    public RespaldoWindow(IRespaldoLocalServicio servicio, SesionUsuarioDto sesion)
    { _servicio = servicio; _sesion = sesion; InitializeComponent(); Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight); }

    private string? Destino(string prefijo)
    {
        var dialogo = new SaveFileDialog { Filter = "Base SQLite (*.db)|*.db", DefaultExt = ".db", AddExtension = true, FileName = $"{prefijo}_{DateTime.Now:yyyyMMdd_HHmmss}.db", OverwritePrompt = true };
        return dialogo.ShowDialog(this) == true ? dialogo.FileName : null;
    }
    private async void Crear_Click(object sender, RoutedEventArgs e)
    {
        var destino = Destino("POS_respaldo");
        if (destino != null) await EjecutarAsync(clave => _servicio.CrearAsync(destino, _sesion, clave));
    }
    private async void Recuperar_Click(object sender, RoutedEventArgs e)
    {
        var dialogo = new OpenFileDialog { Filter = "Base SQLite (*.db)|*.db", CheckFileExists = true };
        if (dialogo.ShowDialog(this) != true) return;
        var destino = Destino("POS_recuperado");
        if (destino == null) return;
        await EjecutarAsync(clave => _servicio.RecuperarCopiaAsync(dialogo.FileName, destino, _sesion, clave));
    }
    private async Task EjecutarAsync(Func<string, Task<ResultadoOperacion<ResultadoRespaldoDto>>> accion)
    {
        if (_ocupado) return;
        var clave = ClaveAdmin.Password; ClaveAdmin.Clear();
        _ocupado = true; Formulario.IsEnabled = false;
        try
        {
            var r = await accion(clave);
            EstadoText.Text = r.Exitoso && r.Valor != null ? $"Copia verificada: {r.Valor.RutaArchivo}\nEsquema: {r.Valor.VersionEsquema}" : r.Error?.Mensaje ?? "Operación rechazada.";
        }
        catch (Exception) { EstadoText.Text = "No se pudo completar la operación. Compruebe el archivo antes de reintentar."; }
        finally { _ocupado = false; Formulario.IsEnabled = true; }
    }
    private void Cerrar_Click(object sender, RoutedEventArgs e) { if (!_ocupado) Close(); }
    protected override void OnClosing(CancelEventArgs e) { if (_ocupado) e.Cancel = true; base.OnClosing(e); }
}
