using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;
using PosCafeteria.Infraestructura.Servicios;
using Xunit;

namespace PosCafeteria.Tests;

public class IntegracionFrontendUsuariosTests
{
    [Fact]
    public async Task Gestion_Usuarios_Respeta_Roles_Y_Estado()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"pos_usuarios_{Guid.NewGuid():N}.db");
        const string clave = "Prueba-123456";
        const string nueva = "Prueba-654321";
        try
        {
            await using var ctx = ConexionSqlite.CrearContexto(ruta);
            await ctx.Database.MigrateAsync();
            ctx.Usuarios.Add(Usuario.Crear("adminqa", clave, RolUsuario.Administrador));
            await ctx.SaveChangesAsync();
            var auth = new AutenticacionServicio(ctx);
            var admin = (await auth.IniciarSesionAsync(new CredencialesIngreso("adminqa", clave))).Valor!;
            var servicio = new UsuariosLocalSqliteServicio(ruta, auth);
            Assert.False((await servicio.CrearAsync("cajeroqa", RolUsuario.Cajero, clave, "incorrecta", admin)).Exitoso);
            Assert.True((await servicio.CrearAsync("cajeroqa", RolUsuario.Cajero, clave, clave, admin)).Exitoso);
            Assert.False((await servicio.CrearAsync("CAJEROQA", RolUsuario.Cajero, clave, clave, admin)).Exitoso);
            var cajero = (await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", clave))).Valor!;
            Assert.False((await servicio.ListarAsync(cajero)).Exitoso);
            Assert.False((await servicio.CrearAsync("otro", RolUsuario.Administrador, clave, clave, cajero)).Exitoso);
            Assert.False((await servicio.CambiarEstadoAsync(admin.UsuarioId, false, clave, admin)).Exitoso);
            Assert.True((await servicio.CambiarEstadoAsync(cajero.UsuarioId, false, clave, admin)).Exitoso);
            Assert.False(auth.SesionActiva(cajero));
            Assert.False((await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", clave))).Exitoso);
            Assert.True((await servicio.CambiarEstadoAsync(cajero.UsuarioId, true, clave, admin)).Exitoso);
            Assert.True((await servicio.RestablecerClaveAsync(cajero.UsuarioId, nueva, clave, admin)).Exitoso);
            Assert.False((await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", clave))).Exitoso);
            var nuevoCajero = (await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", nueva))).Valor!;
            Assert.NotNull(nuevoCajero);
            var caja = new AperturaCajaSqliteServicio(ruta, auth);
            Assert.True((await caja.AbrirTurnoAsync(new AbrirTurnoRequest(nuevoCajero.UsuarioId, 100m), nuevoCajero)).Exitoso);
            Assert.False((await servicio.CambiarEstadoAsync(cajero.UsuarioId, false, clave, admin)).Exitoso);
            var guardado = await ctx.Usuarios.AsNoTracking().SingleAsync(u => u.Id == cajero.UsuarioId);
            Assert.NotEqual(nueva, guardado.Password);
            Assert.True(guardado.VerificarPassword(nueva));
        }
        finally
        {
            foreach (var archivo in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" })
                if (File.Exists(archivo)) File.Delete(archivo);
        }
    }
}
