using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PosCafeteria.Infraestructura.Servicios;
using AppCaja = PosCafeteria.Presentacion.App;

namespace CafeDeMamaOliPOS;

public partial class MainWindow
{
    private void AbrirPedidosQr(object sender, RoutedEventArgs e)
    {
        if (_sesion?.Rol is not ("Administrador" or "Cajero") || _operacionCatalogo ||
            _operacionCliente || _procesandoCobro || _procesandoLogin) return;
        if (_cobroIncierto) { ActualizarPanelCobroPendiente(); return; }
        if (Application.Current is AppCaja app)
            new PedidosQrWindow(app.BandejaQr, () => app.EstadoPedidos) { Owner = this }.ShowDialog();
    }
}

public partial class PedidosQrWindow : Window
{
    private readonly BandejaQrLocal? _local;
    private readonly Func<string> _estado;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromSeconds(5) };
    private IReadOnlyList<PedidoLocalQr>? _anteriores;
    private List<ResumenPedidoQr> _pedidos = [];
    private bool _ocupada;
    private bool _filtrando;
    private Guid? _visible;

    public PedidosQrWindow(BandejaQrLocal? local, Func<string> estado)
    {
        _local = local;
        _estado = estado;
        InitializeComponent();
        Ayuda.Text = "Selecciona un pedido para ver sus productos.";
        _reloj.Tick += Actualizar;
        Loaded += (_, _) => { _reloj.Start(); Actualizar(this, EventArgs.Empty); };
        Closed += (_, _) => _reloj.Stop();
    }

    private async void Actualizar(object? sender, EventArgs e)
    {
        if (_ocupada) return;
        Conexion.Text = _estado();
        if (_local is not { } local)
        {
            Ayuda.Text = "La bandeja está desactivada. Configura la sincronización de pedidos en esta caja y reinicia el POS.";
            return;
        }
        _ocupada = true;
        try
        {
            var filas = await Task.Run(local.Leer);
            if (!IsVisible || (_anteriores is not null && filas.SequenceEqual(_anteriores))) return;
            _pedidos = filas.Select(ResumenPedidoQr.Desde).OrderByDescending(p => p.Pendiente)
                .ThenByDescending(p => p.RegistradoUtc).ToList();
            _anteriores = filas;
            Mostrar();
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException
            or InvalidDataException or FormatException or InvalidOperationException)
        {
            _anteriores = null;
            _pedidos.Clear();
            Mostrar();
            Conexion.Text = "No se pudo leer la bandeja local. Revisa la base de esta caja.";
        }
        finally { _ocupada = false; }
    }

    private void CambiarFiltro(object sender, SelectionChangedEventArgs e) => Mostrar();
    private void Filtrar(object sender, TextChangedEventArgs e) => Mostrar();

    private void Mostrar()
    {
        if (!IsLoaded) return;
        var filtro = Buscar.Text.Trim();
        var visibles = _pedidos.Where(p => p.Coincide(filtro) && (Filtro.SelectedIndex switch
        {
            1 => p.Pendiente,
            2 => p.Resultado == "pendiente",
            3 => p.Estado == "Aceptado",
            4 => p.Estado == "Rechazado",
            5 => p.Resultado == "conflicto",
            _ => true
        })).ToList();
        _filtrando = true;
        Lista.ItemsSource = visibles;
        Lista.SelectedItem = visibles.Find(p => p.Id == _visible) ?? visibles.FirstOrDefault();
        _filtrando = false;
        Cuenta.Text = $"{visibles.Count} de {_pedidos.Count}";
        Vacio.Text = visibles.Count > 0 ? "" : _pedidos.Count == 0 ? "Sin pedidos descargados" : "Sin coincidencias";
        MostrarDetalle();
    }

    private void Seleccionar(object sender, SelectionChangedEventArgs e)
    {
        if (!_filtrando && IsLoaded) MostrarDetalle();
    }

    private void MostrarDetalle()
    {
        var p = Lista.SelectedItem as ResumenPedidoQr;
        if (p?.Id != _visible) Motivo.Clear();
        _visible = p?.Id;
        Detalle.DataContext = p;
        Detalle.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        Ayuda.Visibility = p is null ? Visibility.Visible : Visibility.Collapsed;
        if (p is null) return;
        Acciones.Visibility = p.PuedeDecidir ? Visibility.Visible : Visibility.Collapsed;
        Estado.Text = p.Resultado switch
        {
            "pendiente" => p.Situacion + " · Esperando confirmación del servidor.",
            "conflicto" => $"Conflicto · El servidor indica «{p.Estado}». Verifica con la otra caja.",
            _ when !p.Autorizado => p.Situacion + " · Caja de solo lectura",
            _ => p.Situacion
        };
    }

    private void Aceptar(object sender, RoutedEventArgs e) => Decidir(true);
    private void Rechazar(object sender, RoutedEventArgs e) => Decidir(false);

    private async void Decidir(bool aceptar)
    {
        if (_ocupada || Lista.SelectedItem is not ResumenPedidoQr { PuedeDecidir: true } p ||
            _local is not { } local) return;
        var motivo = aceptar ? null : Motivo.Text.Trim();
        if (!aceptar && string.IsNullOrEmpty(motivo))
        {
            MessageBox.Show(this, "Escribe el motivo para informar al comensal.", "Rechazar pedido");
            Motivo.Focus();
            return;
        }
        _ocupada = true;
        try
        {
            var accion = aceptar ? "Aceptar" : "Rechazar";
            if (MessageBox.Show(this, $"¿{accion} {p.Numero} de {p.Ubicacion} por {p.Importe}?\n" +
                (aceptar ? "Esta acción no registra un cobro." : motivo), "Confirmar decisión",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Acciones.IsEnabled = false;
            await Task.Run(() => local.Encolar(p.Id, aceptar, motivo));
            if (IsVisible && _visible == p.Id)
            {
                Acciones.Visibility = Visibility.Collapsed;
                Estado.Text = "Decisión guardada en caja. Esperando confirmación del servidor.";
                Motivo.Clear();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (IsVisible) MessageBox.Show(this, "No se guardó la decisión. Comprueba el estado y los permisos de la caja.", "Pedidos QR");
        }
        finally
        {
            _ocupada = false;
            Acciones.IsEnabled = true;
            if (IsVisible) Actualizar(this, EventArgs.Empty);
        }
    }
}
