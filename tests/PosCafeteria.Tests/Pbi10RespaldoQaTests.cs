using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi10RespaldoQaTests
{
    private static string CrearRutaTemporal(string prefijo) =>
        Path.Combine(Path.GetTempPath(), $"pos_pbi10_{prefijo}_{Guid.NewGuid():N}.db");

    private static void LimpiarArchivosSqlite(string rutaBase)
    {
        SqliteConnection.ClearAllPools();
        foreach (string archivo in new[] { rutaBase, $"{rutaBase}-wal", $"{rutaBase}-shm" })
        {
            if (File.Exists(archivo))
            {
                File.Delete(archivo);
            }
        }
    }

    [Fact]
    public void RutaPredeterminada_ApuntaALocalAppDataFueraDeInstalacionYRepo()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string esperada = Path.Combine(localAppData, "CafeMamaOli", "datos", "pos.db");

        Assert.Equal(esperada, ConexionSqlite.RutaPredeterminada);
    }

    [Fact]
    public void BackupConSqliteBackupApiEnModoWal_SuperaIntegridadYConservaVentaCobroStockYCaja()
    {
        string rutaActiva = CrearRutaTemporal("activa");
        string rutaBackup = CrearRutaTemporal("backup");

        try
        {
            int ventaId;
            int productoId;
            int cajaId;

            using (var ctx = ConexionSqlite.CrearContexto(rutaActiva, cargarDemo: false))
            {
                ctx.Database.Migrate();
                ctx.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");

                var admin = Usuario.Crear("admin_pbi10", "ClaveSegura123", RolUsuario.Administrador);
                var cat = new Categoria("Cafés");
                ctx.Usuarios.Add(admin);
                ctx.Categorias.Add(cat);
                ctx.SaveChanges();

                var caja = Caja.Abrir(admin.Id, 100.00m);
                var prod = new Producto("Capuchino", 12.00m, stock: 10, stockMinimo: 2, categoriaId: cat.Id);
                ctx.Cajas.Add(caja);
                ctx.Productos.Add(prod);
                ctx.SaveChanges();
                cajaId = caja.Id;
                productoId = prod.Id;

                var venta = new Venta(admin.Id, ModalidadVenta.ParaLlevar);
                venta.AgregarProducto(prod, 2);
                prod.DescontarStock(2);
                venta.Confirmar("OP-PBI10-WAL-1", caja.Id);
                ctx.Ventas.Add(venta);
                ctx.SaveChanges();
                ventaId = venta.Id;

                var pago = Pago.RegistrarEfectivo(venta.Id, caja.Id, admin.Id, 24.00m, 0.00m, 30.00m);
                ctx.Pagos.Add(pago);
                ctx.MovimientosCaja.Add(CajaMovimiento.Crear(
                    caja.Id, admin.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta,
                    MetodoPago.Efectivo, 24.00m, "Venta WAL", venta.Id));
                ctx.SaveChanges();

                // Respaldo coherente mediante SQLite Backup API con base abierta en WAL
                using var origen = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = rutaActiva, Pooling = false }.ToString());
                using var destino = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = rutaBackup, Pooling = false }.ToString());
                origen.Open();
                destino.Open();
                origen.BackupDatabase(destino);
            }

            // Verificar integridad SQLite y datos completos en el archivo de backup
            using (var connBackup = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = rutaBackup, Pooling = false }.ToString()))
            {
                connBackup.Open();
                using var cmd = connBackup.CreateCommand();
                cmd.CommandText = "PRAGMA integrity_check;";
                string? resultadoIntegridad = cmd.ExecuteScalar()?.ToString();
                Assert.Equal("ok", resultadoIntegridad);
            }

            using (var ctxBackup = ConexionSqlite.CrearContexto(rutaBackup, cargarDemo: false))
            {
                var venta = ctxBackup.Ventas.Include(v => v.Detalles).Single(v => v.Id == ventaId);
                var prod = ctxBackup.Productos.Single(p => p.Id == productoId);
                var pago = ctxBackup.Pagos.Single(p => p.VentaId == ventaId);
                var mov = ctxBackup.MovimientosCaja.Single(m => m.CajaId == cajaId && m.VentaId == ventaId);

                Assert.Equal(EstadoVenta.Confirmada, venta.Estado);
                Assert.Equal(24.00m, venta.Total);
                Assert.Equal(8, prod.Stock);
                Assert.Equal(6.00m, pago.Vuelto);
                Assert.Equal(24.00m, mov.Monto);
            }
        }
        finally
        {
            LimpiarArchivosSqlite(rutaActiva);
            LimpiarArchivosSqlite(rutaBackup);
        }
    }

    [Fact]
    public void CandidatoCorrupto_FallaVerificacionDeIntegridad_YDejaBaseActivaIntacta()
    {
        string rutaActiva = CrearRutaTemporal("activa_ok");
        string rutaCorrupta = CrearRutaTemporal("corrupta");

        try
        {
            using (var ctx = ConexionSqlite.CrearContexto(rutaActiva, cargarDemo: false))
            {
                ctx.Database.Migrate();
                ctx.Usuarios.Add(Usuario.Crear("admin_intacto", "ClaveSegura123", RolUsuario.Administrador));
                ctx.SaveChanges();
            }

            // Crear candidato corrupto (no es una base SQLite válida)
            File.WriteAllText(rutaCorrupta, "ARCHIVO_CORRUPTO_NO_ES_SQLITE");

            Assert.Throws<SqliteException>(() =>
            {
                using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = rutaCorrupta, Pooling = false }.ToString());
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA integrity_check;";
                cmd.ExecuteScalar();
            });

            // La base activa original permanece íntegra
            using (var ctxActiva = ConexionSqlite.CrearContexto(rutaActiva, cargarDemo: false))
            {
                var admin = Assert.Single(ctxActiva.Usuarios.ToList());
                Assert.Equal("admin_intacto", admin.NombreUsuario);
            }
        }
        finally
        {
            LimpiarArchivosSqlite(rutaActiva);
            LimpiarArchivosSqlite(rutaCorrupta);
        }
    }

    [Fact]
    public void MigracionCompletaEnArchivoTemporal_AplicaTodasLasMigracionesConIntegridadYClavesForaneas()
    {
        string ruta = CrearRutaTemporal("migracion");
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false);
            ctx.Database.Migrate();

            var aplicadas = ctx.Database.GetAppliedMigrations().ToList();
            var pendientes = ctx.Database.GetPendingMigrations().ToList();

            Assert.NotEmpty(aplicadas);
            Assert.Empty(pendientes);

            using var conn = ctx.Database.GetDbConnection();
            conn.Open();
            using var cmdFk = conn.CreateCommand();
            cmdFk.CommandText = "PRAGMA foreign_keys;";
            Assert.Equal(1L, Convert.ToInt64(cmdFk.ExecuteScalar()));

            using var cmdInt = conn.CreateCommand();
            cmdInt.CommandText = "PRAGMA integrity_check;";
            Assert.Equal("ok", cmdInt.ExecuteScalar()?.ToString());
        }
        finally
        {
            LimpiarArchivosSqlite(ruta);
        }
    }
}
