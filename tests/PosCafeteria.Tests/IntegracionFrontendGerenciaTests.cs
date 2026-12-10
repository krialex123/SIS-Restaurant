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

public class IntegracionFrontendGerenciaTests
{
    [Fact]
    public async Task Gerencia_Lee_Ventas_Y_Cierre_Persistidos_Solo_Admin()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"pos_gerencia_{Guid.NewGuid():N}.db");
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta);
            ctx.Database.Migrate();
            var cafe = new Producto("Cafe QA", 5m, 20);
            ctx.Productos.Add(cafe);
            ctx.Usuarios.Add(Usuario.Crear("adminqa", "Prueba-123456", RolUsuario.Administrador));
            ctx.Usuarios.Add(Usuario.Crear("cajeroqa", "Prueba-123456", RolUsuario.Cajero));
            await ctx.SaveChangesAsync();
            var auth = new AutenticacionServicio(ctx);
            var admin = (await auth.IniciarSesionAsync(new CredencialesIngreso("adminqa", "Prueba-123456"))).Valor!;
            var cajero = (await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", "Prueba-123456"))).Valor!;
            var caja = new AperturaCajaSqliteServicio(ruta, auth);
            var turno = await caja.AbrirTurnoAsync(new AbrirTurnoRequest(admin.UsuarioId, 100m), admin);
            Assert.True(turno.Exitoso, turno.Error?.Mensaje);
            var cobro = new CobroLocalSqliteServicio(ruta, auth);
            var req = new CobroLocalRequest(Guid.NewGuid(), turno.Valor, null, false,
                new[] { new LineaCobroLocal(cafe.Id, 2, 5m) }, 10m,
                new DatosCobroRequest("Efectivo", 0m, 0m, 20m, false));
            Assert.True((await cobro.ConfirmarCobroLocalAsync(req, admin)).Exitoso);
            Assert.True((await cobro.ConfirmarCobroLocalAsync(req with { OperacionId = Guid.NewGuid(), Cobro = new DatosCobroRequest("Tarjeta", 0m, 0m, 10m, true) }, admin)).Exitoso);
            var arqueo = (await caja.ConsultarArqueoAsync(admin)).Valor!;
            Assert.True((await caja.CerrarTurnoAsync(new CerrarTurnoRequest(turno.Valor, admin.UsuarioId, 112m), arqueo, admin)).Exitoso);
            var reporte = new HistorialGerenciaSqliteServicio(ruta, auth);
            Assert.False((await reporte.ConsultarAsync(cajero)).Exitoso);
            var r = await reporte.ConsultarAsync(admin);
            Assert.True(r.Exitoso, r.Error?.Mensaje);
            var datos = r.Valor!;
            Assert.Equal(2, datos.Ventas.Count);
            Assert.Equal(20m, datos.Ventas.Sum(v => v.Consumo));
            Assert.Equal(4, datos.Ventas.SelectMany(v => v.Lineas).Sum(l => l.Cantidad));
            Assert.Equal(2, datos.Ventas.Select(v => v.Comprobante).Distinct().Count());
            var cierre = Assert.Single(datos.Cierres);
            Assert.Equal(110m, cierre.Esperado);
            Assert.Equal(112m, cierre.Contado);
            Assert.Equal(2m, cierre.Diferencia);
            Assert.Equal(20m, cierre.VentasConfirmadasActuales);
            var c = await ctx.Comprobantes.AsNoTracking().FirstAsync();
            Assert.Equal(c.FechaEmisionUtc.AddHours(-5), datos.Ventas.Single(v => v.Comprobante == c.NumeroFormateado).FechaPeru);
            Assert.Equal(2, await ctx.Ventas.CountAsync());
            Assert.Equal(1, await ctx.Cajas.CountAsync());
        }
        finally
        {
            foreach (string f in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
