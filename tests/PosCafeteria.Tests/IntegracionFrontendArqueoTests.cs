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

public class IntegracionFrontendArqueoTests
{
    [Fact]
    public async Task Arqueo_Separa_Digitales_Y_Persiste_Cierre()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"pos_arqueo_{Guid.NewGuid():N}.db");
        try
        {
            int turnoId;
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                ctx.Database.Migrate();
                var producto = new Producto("Cafe QA", 5m, 20);
                ctx.Productos.Add(producto);
                ctx.Usuarios.Add(Usuario.Crear("qa", "Prueba-123456", RolUsuario.Cajero));
                ctx.Usuarios.Add(Usuario.Crear("otroqa", "Prueba-123456", RolUsuario.Cajero));
                await ctx.SaveChangesAsync();
                var auth = new AutenticacionServicio(ctx);
                var sesion = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var otra = (await auth.IniciarSesionAsync(new CredencialesIngreso("otroqa", "Prueba-123456"))).Valor!;
                var caja = new AperturaCajaSqliteServicio(ruta, auth);
                var apertura = await caja.AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, 100m), sesion);
                Assert.True(apertura.Exitoso);
                turnoId = apertura.Valor;
                var cobro = new CobroLocalSqliteServicio(ruta, auth);
                var r = new CobroLocalRequest(Guid.NewGuid(), turnoId, null, false,
                    new[] { new LineaCobroLocal(producto.Id, 2, 5m) }, 10m,
                    new DatosCobroRequest("Efectivo", 0m, 0m, 20m, false));
                Assert.True((await cobro.ConfirmarCobroLocalAsync(r, sesion)).Exitoso);
                Assert.True((await cobro.ConfirmarCobroLocalAsync(r with { OperacionId = Guid.NewGuid(), Cobro = new DatosCobroRequest("Yape / Plin", 0m, 0m, 10m, true) }, sesion)).Exitoso);
                var anterior = (await caja.ConsultarArqueoAsync(sesion)).Valor!;
                Assert.Equal(110m, anterior.Esperado);
                Assert.Equal(10m, anterior.YapePlin);
                var ingreso = new RegistrarMovimientoCajaRequest(turnoId, sesion.UsuarioId, "Ingreso", 20m, "Fondo adicional");
                Assert.False((await caja.RegistrarMovimientoCajaAsync(ingreso with { UsuarioId = otra.UsuarioId }, otra)).Exitoso);
                Assert.True((await caja.RegistrarMovimientoCajaAsync(ingreso, sesion)).Exitoso);
                Assert.True((await caja.RegistrarMovimientoCajaAsync(ingreso with { TipoMovimiento = "Egreso", Monto = 5m }, sesion)).Exitoso);
                Assert.False((await caja.RegistrarMovimientoCajaAsync(ingreso with { TipoMovimiento = "Egreso", Monto = 200m }, sesion)).Exitoso);
                var cierre = new CerrarTurnoRequest(turnoId, sesion.UsuarioId, 124m);
                Assert.False((await caja.CerrarTurnoAsync(cierre, anterior, sesion)).Exitoso);
                var actual = (await caja.ConsultarArqueoAsync(sesion)).Valor!;
                Assert.Equal(125m, actual.Esperado);
                Assert.Equal(30m, actual.Ingresos);
                Assert.Equal(5m, actual.Egresos);
                Assert.Equal(3, actual.Movimientos.Count);
                var resultado = await caja.CerrarTurnoAsync(cierre, actual, sesion);
                Assert.True(resultado.Exitoso, resultado.Error?.Mensaje);
                Assert.Equal(-1m, resultado.Valor!.Diferencia);
                Assert.Equal(10m, resultado.Valor.TotalDigitalFueraGaveta);
                Assert.False((await caja.CerrarTurnoAsync(cierre, actual, sesion)).Exitoso);
                Assert.False((await caja.RegistrarMovimientoCajaAsync(ingreso, sesion)).Exitoso);
                Assert.False((await cobro.ConfirmarCobroLocalAsync(r with { OperacionId = Guid.NewGuid() }, sesion)).Exitoso);
                var historico = (await caja.ConsultarArqueoAsync(sesion)).Valor!;
                Assert.False(historico.PuedeOperar);
                Assert.NotNull(historico.FechaCierreUtc);
                Assert.True((await caja.AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, 50m), sesion)).Exitoso);
            }
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                var cerrado = await ctx.Cajas.SingleAsync(c => c.Id == turnoId);
                Assert.Equal(EstadoCaja.Cerrada, cerrado.Estado);
                Assert.Equal(125m, cerrado.TotalEsperado!.Value);
                Assert.Equal(124m, cerrado.MontoContado!.Value);
                Assert.Equal(-1m, cerrado.Diferencia!.Value);
                Assert.Equal(3, await ctx.MovimientosCaja.CountAsync(m => m.CajaId == turnoId));
                Assert.Equal(2, await ctx.Pagos.CountAsync(p => p.CajaId == turnoId));
            }
        }
        finally
        {
            foreach (string f in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
