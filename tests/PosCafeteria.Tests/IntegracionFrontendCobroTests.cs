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

public class IntegracionFrontendCobroTests
{
    [Fact]
    public async Task Cobro_Atomico_Con_Stock_Pago_Comprobante_Y_Caja()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"pos_cobro_{Guid.NewGuid():N}.db");
        try
        {
            int productoId, ventaId;
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                ctx.Database.Migrate();
                var producto = new Producto("Sandwich QA", 8m, 20);
                ctx.Productos.Add(producto);
                ctx.Usuarios.Add(Usuario.Crear("qa", "Prueba-123456", RolUsuario.Cajero));
                await ctx.SaveChangesAsync();
                productoId = producto.Id;
                var auth = new AutenticacionServicio(ctx);
                var sesion = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var caja = new AperturaCajaSqliteServicio(ruta, auth);
                var turno = await caja.AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, 100m), sesion);
                Assert.True(turno.Exitoso);
                var svc = new CobroLocalSqliteServicio(ruta, auth);
                var r = new CobroLocalRequest(Guid.NewGuid(), turno.Valor, null, false,
                    new[] { new LineaCobroLocal(productoId, 1, 8m) }, 8m,
                    new DatosCobroRequest("Efectivo", 0m, 0m, 10m, false));
                Assert.False((await svc.ConfirmarCobroLocalAsync(r with { Cobro = new DatosCobroRequest("Tarjeta", 0m, 0m, 10m, true) }, sesion)).Exitoso);
                Assert.False((await svc.ConfirmarCobroLocalAsync(r with { Lineas = new[] { new LineaCobroLocal(productoId, 21, 8m) }, TotalMostrado = 168m }, sesion)).Exitoso);
                Assert.Empty(await ctx.Ventas.AsNoTracking().ToListAsync());
                Assert.Equal(20, (await ctx.Productos.AsNoTracking().SingleAsync(p => p.Id == productoId)).Stock);
                var resultado = await svc.ConfirmarCobroLocalAsync(r, sesion);
                Assert.True(resultado.Exitoso, resultado.Error?.Mensaje);
                ventaId = resultado.Valor!.VentaId;
                Assert.Equal(2m, resultado.Valor.Vuelto);
                Assert.Equal(6.78m, resultado.Valor.BaseInformativa);
                Assert.Equal(1.22m, resultado.Valor.ImpuestoInformativo);
                Assert.False((await svc.ConfirmarCobroLocalAsync(r, sesion)).Exitoso);
                var digital = await svc.ConfirmarCobroLocalAsync(r with { OperacionId = Guid.NewGuid(), Cobro = new DatosCobroRequest("Yape / Plin", 0m, 0m, 8m, true) }, sesion);
                Assert.True(digital.Exitoso, digital.Error?.Mensaje);
                Assert.Equal(0m, digital.Valor!.Vuelto);
                Assert.Equal("INT-001-000002", digital.Valor.SerieNumeroComprobante);
            }
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                Assert.Equal(2, await ctx.Ventas.CountAsync());
                var venta = await ctx.Ventas.Include(v => v.Detalles).SingleAsync(v => v.Id == ventaId);
                Assert.Equal(EstadoVenta.Confirmada, venta.Estado);
                Assert.Single(venta.Detalles);
                Assert.Equal(8m, venta.Total);
                Assert.Equal(18, (await ctx.Productos.SingleAsync(p => p.Id == productoId)).Stock);
                Assert.Equal(2, await ctx.MovimientosStock.CountAsync(m => m.VentaId != null));
                Assert.Equal(2, await ctx.Pagos.CountAsync());
                Assert.Equal(2, await ctx.Comprobantes.CountAsync());
                Assert.Equal(8m, (await ctx.MovimientosCaja.SingleAsync(m => m.VentaId == ventaId)).Monto);
                Assert.Equal(1, await ctx.MovimientosCaja.CountAsync(m => m.VentaId != null));
            }
        }
        finally
        {
            foreach (string f in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
