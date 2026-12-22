using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;

namespace CafeDeMamaOliPOS;

public partial class UsuariosWindow : Window
{
    private readonly IUsuariosLocalServicio _servicio;
    private readonly SesionUsuarioDto _sesion;
    private bool _ocupado;
    public bool RequiereReinicioSesion { get; private set; }

    public UsuariosWindow(IUsuariosLocalServicio servicio, SesionUsuarioDto sesion)
    {
        _servicio = servicio;
        _sesion = sesion;
        InitializeComponent();
        // Ajuste al área de trabajo del monitor (barra de tareas y escalado); permite redimensionar.
        Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight);
        RolCombo.ItemsSource = Enum.GetValues<RolUsuario>();
        CargarSeleccion();
        Loaded += async (_, _) => await EjecutarAsync(null);
    }

    private void LimpiarClaves()
    {
        NuevaClave.Clear();
        ConfirmarNuevaClave.Clear();
        ClaveAdmin.Clear();
    }

    private void UsuariosGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ocupado || !IsLoaded) return;
        CargarSeleccion();
        EstadoText.Text = "";
    }

    private void CargarSeleccion()
    {
        LimpiarClaves();
        var usuario = UsuariosGrid.SelectedItem as UsuarioLocalVista;
        bool seleccionado = usuario != null;
        bool propia = seleccionado && usuario!.Id == _sesion.UsuarioId;
        ModoText.Text = seleccionado ? $"Editando: {usuario!.NombreUsuario}" : "Nuevo usuario";
        NombreText.Text = usuario?.NombreUsuario ?? "";
        RolCombo.SelectedItem = usuario?.Rol ?? RolUsuario.Cajero;
        RolCombo.IsEnabled = !propia;
        CrearButton.IsEnabled = !seleccionado;
        ActualizarButton.IsEnabled = seleccionado;
        EstadoButton.IsEnabled = seleccionado && !propia;
        EstadoButton.Content = seleccionado ? (usuario!.Activo ? "Desactivar" : "Activar") : "Activar / Desactivar";
    }

    private void Nuevo_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado) return;
        UsuariosGrid.SelectedItem = null;
        CargarSeleccion();
        EstadoText.Text = "Ingrese los datos del nuevo usuario.";
        NombreText.Focus();
    }

    private bool ValidarClaves(bool obligatoria)
    {
        string nueva = NuevaClave.Password;
        if ((obligatoria || nueva.Length > 0) && (nueva.Length < 6 || string.IsNullOrWhiteSpace(nueva)))
        {
            EstadoText.Text = "La nueva contraseña debe tener al menos 6 caracteres.";
            NuevaClave.Focus();
            return false;
        }
        if (nueva != ConfirmarNuevaClave.Password)
        {
            EstadoText.Text = "Las contraseñas nuevas no coinciden.";
            ConfirmarNuevaClave.Focus();
            return false;
        }
        if (string.IsNullOrWhiteSpace(ClaveAdmin.Password))
        {
            EstadoText.Text = "Ingrese la contraseña actual del administrador conectado.";
            ClaveAdmin.Focus();
            return false;
        }
        return true;
    }

    private async Task EjecutarAsync(Func<Task<ResultadoOperacion>>? accion, bool cerrarSesionAlGuardar = false)
    {
        if (_ocupado) return;
        int? id = (UsuariosGrid.SelectedItem as UsuarioLocalVista)?.Id;
        _ocupado = true;
        Formulario.IsEnabled = UsuariosGrid.IsEnabled = false;
        bool guardado = false;
        try
        {
            EstadoText.Text = "Procesando...";
            if (accion != null)
            {
                var resultado = await accion();
                if (!resultado.Exitoso)
                {
                    EstadoText.Text = resultado.Error?.Mensaje ?? "Operación rechazada.";
                    return;
                }
                guardado = true;
                if (cerrarSesionAlGuardar)
                {
                    RequiereReinicioSesion = true;
                    return;
                }
            }
            var lista = await _servicio.ListarAsync(_sesion);
            if (!lista.Exitoso || lista.Valor == null)
            {
                UsuariosGrid.ItemsSource = null;
                CargarSeleccion();
                EstadoText.Text = (guardado ? "Cambios guardados, pero no se pudo refrescar. " : "") + (lista.Error?.Mensaje ?? "No se pudo consultar.");
                return;
            }
            UsuariosGrid.ItemsSource = lista.Valor;
            UsuariosGrid.SelectedItem = id.HasValue ? lista.Valor.FirstOrDefault(u => u.Id == id.Value) : null;
            CargarSeleccion();
            EstadoText.Text = guardado ? "Cambios guardados correctamente en SQLite." : "Lista de usuarios actualizada.";
        }
        catch (Exception)
        {
            EstadoText.Text = guardado ? "Cambios guardados, pero no se pudo refrescar la lista." : "No se pudo confirmar la operación. Refresque antes de reintentar.";
        }
        finally
        {
            LimpiarClaves();
            _ocupado = false;
            Formulario.IsEnabled = UsuariosGrid.IsEnabled = true;
            if (RequiereReinicioSesion) Close();
        }
    }

    private async void Crear_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || UsuariosGrid.SelectedItem != null) return;
        string nombre = NombreText.Text.Trim();
        if (string.IsNullOrWhiteSpace(nombre) || RolCombo.SelectedItem is not RolUsuario rol)
        {
            EstadoText.Text = "Ingrese un nombre y seleccione un rol.";
            return;
        }
        if (!ValidarClaves(true)) return;
        string nueva = NuevaClave.Password;
        string admin = ClaveAdmin.Password;
        await EjecutarAsync(() => _servicio.CrearAsync(nombre, rol, nueva, admin, _sesion));
    }

    private async void Actualizar_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado) return;
        if (UsuariosGrid.SelectedItem is not UsuarioLocalVista usuario)
        {
            EstadoText.Text = "Seleccione el usuario que desea actualizar.";
            return;
        }
        string nombre = NombreText.Text.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(nombre) || RolCombo.SelectedItem is not RolUsuario rol)
        {
            EstadoText.Text = "Ingrese un nombre y seleccione un rol.";
            return;
        }
        string? nueva = NuevaClave.Password.Length == 0 ? null : NuevaClave.Password;
        if (nombre == usuario.NombreUsuario && rol == usuario.Rol && nueva == null)
        {
            EstadoText.Text = "No se detectaron cambios.";
            return;
        }
        if (!ValidarClaves(false)) return;
        bool propia = usuario.Id == _sesion.UsuarioId;
        string mensaje = $"¿Actualizar los datos de {usuario.NombreUsuario}?" + (propia ? "\n\nDeberá volver a iniciar sesión." : "");
        if (MessageBox.Show(mensaje, "Confirmar actualización", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            LimpiarClaves();
            return;
        }
        string admin = ClaveAdmin.Password;
        await EjecutarAsync(() => _servicio.ActualizarAsync(usuario.Id, nombre, rol, nueva, admin, _sesion), propia);
    }

    private async void Estado_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || UsuariosGrid.SelectedItem is not UsuarioLocalVista usuario || usuario.Id == _sesion.UsuarioId) return;
        string admin = ClaveAdmin.Password;
        if (string.IsNullOrWhiteSpace(admin))
        {
            EstadoText.Text = "Confirme su contraseña de administrador.";
            return;
        }
        if (MessageBox.Show($"¿{(usuario.Activo ? "Desactivar" : "Activar")} la cuenta {usuario.NombreUsuario}?", "Confirmar", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            LimpiarClaves();
            return;
        }
        await EjecutarAsync(() => _servicio.CambiarEstadoAsync(usuario.Id, !usuario.Activo, admin, _sesion));
    }

    private async void Refrescar_Click(object sender, RoutedEventArgs e) => await EjecutarAsync(null);
    private void Cerrar_Click(object sender, RoutedEventArgs e) { if (!_ocupado) Close(); }
    protected override void OnClosing(CancelEventArgs e) { if (_ocupado) e.Cancel = true; base.OnClosing(e); }
}
