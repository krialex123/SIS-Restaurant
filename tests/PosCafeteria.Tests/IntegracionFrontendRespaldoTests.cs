using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;
using PosCafeteria.Infraestructura.Servicios;
using Xunit;

namespace PosCafeteria.Tests;

public class IntegracionFrontendRespaldoTests
{
    [Fact]
    public async Task Respaldo_Recupera_Datos_Sin_Reemplazar_Base_Activa()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"pos_respaldo_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string ruta = Path.Combine(dir, "activa.db"), respaldo = Path.Combine(dir, "respaldo.db"), recuperada = Path.Combine(dir, "recuperada.db"), invalida = Path.Combine(dir, "invalida.db");
        const string clave = "Prueba-123456";
        try
        {
            await using var ctx = ConexionSqlite.CrearContexto(ruta);
            await ctx.Database.MigrateAsync();
            // Mantiene la conexión WAL abierta para probar la API de backup, no una copia de archivos.
            await using var wal = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = ruta, Pooling = false }.ToString());
            await wal.OpenAsync();
            using (var cmd = wal.CreateCommand()) { cmd.CommandText = "PRAGMA journal_mode=WAL"; Assert.Equal("wal", (string?)cmd.ExecuteScalar()); }
            ctx.Usuarios.AddRange(Usuario.Crear("adminqa", clave, RolUsuario.Administrador), Usuario.Crear("cajeroqa", clave, RolUsuario.Cajero));
            await ctx.SaveChangesAsync();
            var auth = new AutenticacionServicio(ctx);
            var admin = (await auth.IniciarSesionAsync(new CredencialesIngreso("adminqa", clave))).Valor!;
            var cajero = (await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", clave))).Valor!;
            var servicio = new RespaldoLocalSqliteServicio(ruta, auth);
            Assert.False((await servicio.CrearAsync(respaldo, cajero, clave)).Exitoso);
            Assert.False((await servicio.CrearAsync(respaldo, admin, "incorrecta")).Exitoso);
            Assert.False(File.Exists(respaldo));
            var r = await servicio.CrearAsync(respaldo, admin, clave);
            Assert.True(r.Exitoso, r.Error?.Mensaje);
            Assert.True(File.Exists(respaldo));
            Assert.False((await servicio.CrearAsync(respaldo, admin, clave)).Exitoso);
            Assert.False((await servicio.RecuperarCopiaAsync(respaldo, ruta, admin, clave)).Exitoso);
            ctx.Usuarios.Add(Usuario.Crear("posterior", clave, RolUsuario.Cajero));
            await ctx.SaveChangesAsync();
            var recuperacion = await servicio.RecuperarCopiaAsync(respaldo, recuperada, admin, clave);
            Assert.True(recuperacion.Exitoso, recuperacion.Error?.Mensaje);
            await using var copia = ConexionSqlite.CrearContexto(recuperada);
            Assert.Equal(2, await copia.Usuarios.CountAsync());
            Assert.Equal(3, await ctx.Usuarios.CountAsync());
            await File.WriteAllTextAsync(invalida, "no es SQLite");
            string destinoInvalido = Path.Combine(dir, "rechazada.db");
            Assert.False((await servicio.RecuperarCopiaAsync(invalida, destinoInvalido, admin, clave)).Exitoso);
            Assert.False(File.Exists(destinoInvalido));
        }
        finally { Directory.Delete(dir, true); }
    }
}
