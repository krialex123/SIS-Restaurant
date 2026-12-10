using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;
using PosCafeteria.Infraestructura.Servicios;
using Xunit;

namespace PosCafeteria.Tests;

public class IntegracionFrontendAnulacionesTests
{
    [Fact]
    public async Task Anulacion_Conserva_Historia_Repone_Stock_Y_Revierte_Caja()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"pos_anulacion_{Guid.NewGuid():N}.db");
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta);
            ctx.Database.Migrate();
            var p = new Producto("Cafe QA", 5m, 20);
            ctx.Productos.Add(p);
            ctx.Usuarios.Add(Usuario.Crear("adminqa", "Prueba-123456", RolUsuario.Administrador));
            ctx.Usuarios.Add(Usuario.Crear("cajeroqa", "Prueba-123456", RolUsuario.Cajero));
            await ctx.SaveChangesAsync();
            var auth = new AutenticacionServicio(ctx);
            var admin = (await auth.IniciarSesionAsync(new CredencialesIngreso("adminqa", "Prueba-123456"))).Valor!;
            var cajero = (await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", "Prueba-123456"))).Valor!;
            var caja = new AperturaCajaSqliteServicio(ruta, auth);
            var apertura = await caja.AbrirTurnoAsync(new AbrirTurnoRequest(admin.UsuarioId, 100m), admin);
            Assert.True(apertura.Exitoso);
            var turno = apertura.Valor;
            var cobro = new CobroLocalSqliteServicio(ruta, auth);
            var r = new CobroLocalRequest(Guid.NewGuid(), turno, null, false, new[] { new LineaCobroLocal(p.Id, 2, 5m) }, 10m,
                new DatosCobroRequest("Efectivo", 0m, 0m, 20m, false));
            var cash = await cobro.ConfirmarCobroLocalAsync(r, admin);
            Assert.True(cash.Exitoso, cash.Error?.Mensaje);
            var digital = await cobro.ConfirmarCobroLocalAsync(r with { OperacionId = Guid.NewGuid(), Cobro = new DatosCobroRequest("Yape / Plin", 0m, 0m, 10m, true) }, admin);
            Assert.True(digital.Exitoso, digital.Error?.Mensaje);
            var svc = new AnulacionLocalSqliteServicio(ruta, auth);
            Assert.False((await svc.ConsultarAsync(cajero)).Exitoso);
            async Task<AnularVentaRequest> Solicitud(int id)
            {
                var a = await auth.ReautenticarAdminAsync(new CredencialesReautenticacion("adminqa", "Prueba-123456", "ANULAR_VENTA", id.ToString(), 10m, "Prueba de devolución"));
                Assert.True(a.Exitoso, a.Error?.Mensaje);
                return new AnularVentaRequest(Guid.NewGuid(), id, turno, a.Valor!, false);
            }
            var req = await Solicitud(cash.Valor!.VentaId);
            Assert.False((await svc.AnularAsync(req, cajero, null)).Exitoso);
            Assert.False((await svc.AnularAsync(req with { Autorizacion = req.Autorizacion with { Motivo = "Alterado" } }, admin, null)).Exitoso);
            var anulada = await svc.AnularAsync(req, admin, null);
            Assert.True(anulada.Exitoso, anulada.Error?.Mensaje);
            Assert.False((await svc.AnularAsync(await Solicitud(req.VentaId), admin, null)).Exitoso);
            var vista = (await caja.ConsultarArqueoAsync(admin)).Valor!;
            Assert.Equal(100m, vista.Esperado);
            Assert.Equal(10m, vista.Egresos);
            Assert.Equal(0m, vista.VentasEfectivo);
            Assert.Equal(10m, vista.YapePlin);
            var reqDigital = await Solicitud(digital.Valor!.VentaId);
            Assert.False((await svc.AnularAsync(reqDigital, admin, null)).Exitoso);
            Assert.True((await svc.AnularAsync(reqDigital with { ReembolsoExternoVerificado = true }, admin, "QA-REF-01")).Exitoso);
            vista = (await caja.ConsultarArqueoAsync(admin)).Valor!;
            Assert.Equal(100m, vista.Esperado);
            Assert.Equal(0m, vista.YapePlin);
            Assert.Equal(20, (await ctx.Productos.AsNoTracking().SingleAsync()).Stock);
            Assert.Equal(2, await ctx.Ventas.CountAsync(v => v.Estado == EstadoVenta.Anulada));
            Assert.Equal(2, await ctx.Pagos.CountAsync());
            Assert.Equal(2, await ctx.Comprobantes.CountAsync());
            Assert.Equal(2, await ctx.MovimientosCaja.CountAsync(m => m.Origen == OrigenMovimientoCaja.Reembolso));
            var historial = (await svc.ConsultarAsync(admin)).Valor!;
            Assert.All(historial, v => { Assert.False(v.Anulable); Assert.Equal("Anulada", v.Estado); });
            var gerencia = (await new HistorialGerenciaSqliteServicio(ruta, auth).ConsultarAsync(admin)).Valor!;
            Assert.Empty(gerencia.Ventas);
            var tercera = await cobro.ConfirmarCobroLocalAsync(r with { OperacionId = Guid.NewGuid() }, admin);
            Assert.True(tercera.Exitoso);
            vista = (await caja.ConsultarArqueoAsync(admin)).Valor!;
            Assert.True((await caja.CerrarTurnoAsync(new CerrarTurnoRequest(turno, admin.UsuarioId, 110m), vista, admin)).Exitoso);
            Assert.False((await svc.AnularAsync(await Solicitud(tercera.Valor!.VentaId), admin, null)).Exitoso);
        }
        finally
        {
            foreach (string f in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
