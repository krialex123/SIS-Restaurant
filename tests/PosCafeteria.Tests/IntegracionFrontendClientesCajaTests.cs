using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;
using PosCafeteria.Infraestructura.Servicios;
using Xunit;

namespace PosCafeteria.Tests;

public class IntegracionFrontendClientesCajaTests
{
    [Fact]
    public async Task Cliente_Y_Turno_Se_Recuperan_Desde_Otro_Contexto()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"pos_clientes_caja_{Guid.NewGuid():N}.db");
        try
        {
            int clienteId, turnoId;
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                ctx.Database.Migrate();
                ctx.Usuarios.Add(Usuario.Crear("qa", "Prueba-123456", RolUsuario.Cajero));
                await ctx.SaveChangesAsync();
                var auth = new AutenticacionServicio(ctx);
                var sesion = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var clientes = new ClienteSqliteServicio(ruta);
                var cliente = await clientes.GestionarClienteAsync(new GestionarClienteRequest(null, "Dni", "12345678", "Cliente QA", null, null, null));
                Assert.True(cliente.Exitoso);
                clienteId = cliente.Valor!.Id;
                Assert.False((await clientes.GestionarClienteAsync(new GestionarClienteRequest(null, "Dni", "12345678", "Duplicado QA", null, null, null))).Exitoso);
                Assert.False((await clientes.GestionarClienteAsync(new GestionarClienteRequest(null, "Dni", "12345679", "Cliente QA", null, "Dirección", null))).Exitoso);
                var caja = new AperturaCajaSqliteServicio(ruta, auth);
                var inicial = await caja.ConsultarTurnoAsync(sesion);
                Assert.True(inicial.Exitoso);
                Assert.Null(inicial.Valor);
                Assert.False((await caja.AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, -1m), sesion)).Exitoso);
                var turno = await caja.AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, 100m), sesion);
                Assert.True(turno.Exitoso);
                turnoId = turno.Valor;
                Assert.False((await caja.AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, 100m), sesion)).Exitoso);
                auth.CerrarSesion(sesion.SesionId);
                Assert.False((await caja.ConsultarTurnoAsync(sesion)).Exitoso);
            }
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                var auth = new AutenticacionServicio(ctx);
                var sesion = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var cliente = await new ClienteSqliteServicio(ruta).BuscarDniAsync("12345678");
                Assert.Equal(clienteId, cliente.Valor!.Id);
                var turno = await new AperturaCajaSqliteServicio(ruta, auth).ConsultarTurnoAsync(sesion);
                Assert.Equal(turnoId, turno.Valor!.Id);
                Assert.Equal(100m, turno.Valor.MontoInicial);
            }
        }
        finally
        {
            foreach (string f in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
