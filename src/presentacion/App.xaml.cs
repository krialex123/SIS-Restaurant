using System;
using System.Windows;
using System.IO;
using System.Linq;
using CafeDeMamaOliPOS;
using CafeDeMamaOliPOS.Bocetos;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Infraestructura.Persistencia;
using PosCafeteria.Infraestructura.Servicios;

namespace PosCafeteria.Presentacion;

public partial class App : Application
{
    private CafeteriaDbContext? _contexto;
    private RegistroCobroPendienteArchivo? _registroCobro;

    private System.Threading.CancellationTokenSource? _detener;
    public BandejaQrLocal? BandejaQr { get; private set; }
    public string EstadoPedidos { get; private set; } = "Sincronización desactivada.";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (AbrirVentanaDemostracion(e.Args))
            return;

        try
        {
            // Se conserva la ruta y las migraciones de Alexander.
            string ruta = Environment.GetEnvironmentVariable("RUTA_DB") ?? ConexionSqlite.RutaPredeterminada;
            if (string.IsNullOrWhiteSpace(ruta) || ruta == ":memory:" || !File.Exists(ruta))
                throw new InvalidOperationException("Selecciona una base SQLite existente mediante RUTA_DB. No se creará ni migrará automáticamente.");
            _contexto = ConexionSqlite.CrearContexto(ruta);
            if (_contexto.Database.GetPendingMigrations().Any())
                throw new InvalidOperationException("La base tiene migraciones pendientes. Coordina su actualización con el responsable de persistencia.");
            _registroCobro = new RegistroCobroPendienteArchivo(ruta);
            var autenticacion = new AutenticacionServicio(_contexto);
            var inventario = new InventarioServicio(_contexto, autenticacion);
            MainWindow = new MainWindow(autenticacion, inventario, new ClienteSqliteServicio(ruta), new AperturaCajaSqliteServicio(ruta, autenticacion), new CobroLocalSqliteServicio(ruta, autenticacion), new HistorialGerenciaSqliteServicio(ruta, autenticacion), new BorradoresLocalSqliteServicio(ruta, autenticacion), new AnulacionLocalSqliteServicio(ruta, autenticacion), new UsuariosLocalSqliteServicio(ruta, autenticacion), new RespaldoLocalSqliteServicio(ruta, autenticacion), _registroCobro);
            MainWindow.Show();
            IniciarPedidos(ruta);
        }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudo iniciar SQLite.\n" + ex.Message,
                "Inicio del POS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private bool AbrirVentanaDemostracion(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--demo-mesas", StringComparison.OrdinalIgnoreCase)))
        {
            MainWindow = new MesasWindow(MesasWindow.LeerTamanoDemo(args));
            MainWindow.Show();
            return true;
        }

        if (args.Any(a => string.Equals(a, "--demo-boceto-caja", StringComparison.OrdinalIgnoreCase)))
        {
            MainWindow = new CajaBocetoWindow();
            MainWindow.Show();
            return true;
        }

        if (args.Any(a => string.Equals(a, "--demo-boceto-catalogo", StringComparison.OrdinalIgnoreCase)))
        {
            MainWindow = new CatalogoBocetoWindow();
            MainWindow.Show();
            return true;
        }

        return false;
    }

    private void IniciarPedidos(string ruta)
    {
        if (Environment.GetEnvironmentVariable("SIS_SYNC_PEDIDOS") != "1") return;
        try
        {
            var bandeja = new BandejaQrLocal(ruta,
                Guid.Parse(Environment.GetEnvironmentVariable("SIS_EMPRESA_ID") ?? ""),
                Guid.Parse(Environment.GetEnvironmentVariable("SIS_SUCURSAL_ID") ?? ""),
                Guid.Parse(Environment.GetEnvironmentVariable("SIS_DISPOSITIVO_ID") ?? ""));
            var servicio = new SincronizadorPedidos(bandeja,
                new Uri(Environment.GetEnvironmentVariable("SIS_API_URL") ?? "", UriKind.Absolute),
                Environment.GetEnvironmentVariable("SIS_TOKEN_POS") ?? "");
            BandejaQr = bandeja;
            _detener = new System.Threading.CancellationTokenSource();
            var ct = _detener.Token;
            EstadoPedidos = "Conectando con la API.";
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                using (servicio)
                {
                    try
                    {
                        await servicio.EjecutarAsync(estado =>
                        {
                            EstadoPedidos = estado;
                            System.Diagnostics.Trace.WriteLine(estado);
                        }, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                    catch (Exception fallo)
                    {
                        EstadoPedidos = $"Sincronización detenida ({fallo.GetType().Name}).";
                        System.Diagnostics.Trace.WriteLine(EstadoPedidos);
                    }
                }
            });
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            EstadoPedidos = "Revisar la configuración de la sincronización de pedidos.";
            MessageBox.Show(EstadoPedidos, "Pedidos QR", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _detener?.Cancel();
        _registroCobro?.Dispose();
        _contexto?.Dispose();
        base.OnExit(e);
    }
}
