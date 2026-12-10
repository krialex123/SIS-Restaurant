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

public class IntegracionFrontendBorradoresTests
{
    [Fact]
    public async Task Guardar_Recuperar_Confirmar_Y_Descartar_Sin_Duplicar()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"pos_pedidos_{Guid.NewGuid():N}.db");
        try
        {
            int id, prod;
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                ctx.Database.Migrate();
                var p = new Producto("Cafe QA", 5m, 20);
                ctx.Productos.Add(p);
                ctx.Usuarios.Add(Usuario.Crear("qa", "Prueba-123456", RolUsuario.Cajero));
                ctx.Usuarios.Add(Usuario.Crear("otro", "Prueba-123456", RolUsuario.Cajero));
                await ctx.SaveChangesAsync();
                prod = p.Id;
                var auth = new AutenticacionServicio(ctx);
                var s = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var otro = (await auth.IniciarSesionAsync(new CredencialesIngreso("otro", "Prueba-123456"))).Valor!;
                var svc = new BorradoresLocalSqliteServicio(ruta, auth);
                var guardado = await svc.GuardarAsync(null, null, false, new[] { new LineaCobroLocal(prod, 1, 5m) }, s);
                Assert.True(guardado.Exitoso, guardado.Error?.Mensaje);
                id = guardado.Valor;
                Assert.True((await svc.GuardarAsync(id, null, false, new[] { new LineaCobroLocal(prod, 2, 5m) }, s)).Exitoso);
                Assert.Empty((await svc.ListarAsync(otro)).Valor!);
                Assert.False((await svc.DescartarAsync(id, otro)).Exitoso);
                Assert.Equal(20, (await ctx.Productos.AsNoTracking().SingleAsync()).Stock);
                Assert.Empty(await ctx.Pagos.ToListAsync());
            }
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                var auth = new AutenticacionServicio(ctx);
                var s = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var svc = new BorradoresLocalSqliteServicio(ruta, auth);
                var b = Assert.Single((await svc.ListarAsync(s)).Valor!);
                Assert.Equal(id, b.Borrador.Id);
                Assert.Equal(2, Assert.Single(b.Borrador.Lineas).Cantidad);
                var caja = await new AperturaCajaSqliteServicio(ruta, auth).AbrirTurnoAsync(new AbrirTurnoRequest(s.UsuarioId, 100m), s);
                Assert.True(caja.Exitoso);
                var cobro = new CobroLocalSqliteServicio(ruta, auth);
                var req = new CobroLocalRequest(Guid.NewGuid(), caja.Valor, null, false, new[] { new LineaCobroLocal(prod, 2, 5m) }, 10m, new DatosCobroRequest("Efectivo", 0m, 0m, 15m, false), id);
                var ok = await cobro.ConfirmarCobroLocalAsync(req, s);
                Assert.True(ok.Exitoso, ok.Error?.Mensaje);
                Assert.Equal(id, ok.Valor!.VentaId);
                Assert.Equal(5m, ok.Valor.Vuelto);
                Assert.False((await cobro.ConfirmarCobroLocalAsync(req with { OperacionId = Guid.NewGuid() }, s)).Exitoso);
                Assert.False((await svc.DescartarAsync(id, s)).Exitoso);
                var cancelar = await svc.GuardarAsync(null, null, false, new[] { new LineaCobroLocal(prod, 1, 5m) }, s);
                Assert.True(cancelar.Exitoso);
                Assert.True((await svc.DescartarAsync(cancelar.Valor, s)).Exitoso);
                Assert.Empty((await svc.ListarAsync(s)).Valor!);
                Assert.Equal(1, await ctx.Ventas.CountAsync());
                Assert.Equal(18, (await ctx.Productos.AsNoTracking().SingleAsync()).Stock);
                Assert.Equal(1, await ctx.Pagos.CountAsync());
                Assert.Equal(1, await ctx.Comprobantes.CountAsync());
            }
        }
        finally
        {
            foreach (var f in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" }) if (File.Exists(f)) File.Delete(f);
        }
    }
}
