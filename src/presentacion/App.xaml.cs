using System;
using System.Windows;
using System.IO;
using System.Linq;
using CafeDeMamaOliPOS;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Infraestructura.Persistencia;
using PosCafeteria.Infraestructura.Servicios;

namespace PosCafeteria.Presentacion;

public partial class App : Application
{
    private CafeteriaDbContext? _contexto;
    private RegistroCobroPendienteArchivo? _registroCobro;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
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
        }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudo iniciar SQLite.\n" + ex.Message,
                "Inicio del POS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _registroCobro?.Dispose();
        _contexto?.Dispose();
        base.OnExit(e);
    }
}
