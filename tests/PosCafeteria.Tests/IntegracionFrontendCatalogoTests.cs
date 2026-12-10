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

public class IntegracionFrontendCatalogoTests
{
    [Fact]
    public async Task Login_Catalogo_Stock_Reinicio_Y_Permisos()
    {
        string ruta = Path.Combine(Path.GetTempPath(), $"pos_ui_{Guid.NewGuid():N}.db");
        try
        {
            int id;
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                ctx.Database.Migrate();
                ctx.Usuarios.AddRange(Usuario.Crear("adminqa", "Prueba-123456", RolUsuario.Administrador), Usuario.Crear("cajeroqa", "Prueba-123456", RolUsuario.Cajero));
                var categoria = new Categoria("QA");
                ctx.Categorias.Add(categoria);
                await ctx.SaveChangesAsync();
                var auth = new AutenticacionServicio(ctx);
                var servicio = new InventarioServicio(ctx, auth);
                Assert.False((await auth.IniciarSesionAsync(new CredencialesIngreso("adminqa", "incorrecta"))).Exitoso);
                var admin = (await auth.IniciarSesionAsync(new CredencialesIngreso("adminqa", "Prueba-123456"))).Valor!;
                var cajero = (await auth.IniciarSesionAsync(new CredencialesIngreso("cajeroqa", "Prueba-123456"))).Valor!;
                var creado = await servicio.GuardarProductoAsync(new GuardarProductoCatalogoRequest(null, "Café QA", 5m, categoria.Id, true, admin.UsuarioId, admin.SesionId));
                Assert.True(creado.Exitoso);
                id = creado.Valor;
                Assert.False((await servicio.RegistrarMovimientoStockAsync(new MovimientoStockRequest(id, "Entrada", 5, "QA", cajero.UsuarioId, cajero.SesionId))).Exitoso);
                Assert.True((await servicio.RegistrarMovimientoStockAsync(new MovimientoStockRequest(id, "Entrada", 5, "QA", admin.UsuarioId, admin.SesionId))).Exitoso);
                Assert.False((await servicio.RegistrarMovimientoStockAsync(new MovimientoStockRequest(id, "Salida", 6, "QA", admin.UsuarioId, admin.SesionId))).Exitoso);
                Assert.True((await servicio.RegistrarMovimientoStockAsync(new MovimientoStockRequest(id, "Salida", 2, "QA", admin.UsuarioId, admin.SesionId))).Exitoso);
                var productos = await servicio.ConsultarCatalogoAsync(new FiltroCatalogoRequest("Café QA", categoria.Id));
                Assert.Equal(3, Assert.Single(productos.Valor!).Stock);
                auth.CerrarSesion(admin.SesionId);
                Assert.False((await servicio.RegistrarMovimientoStockAsync(new MovimientoStockRequest(id, "Entrada", 1, "QA", admin.UsuarioId, admin.SesionId))).Exitoso);
            }
            using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                Assert.Equal(3, (await ctx.Productos.SingleAsync(p => p.Id == id)).Stock);
                Assert.Equal(2, await ctx.MovimientosStock.CountAsync(m => m.ProductoId == id));
            }
        }
        finally
        {
            foreach (string f in new[] { ruta, ruta + "-wal", ruta + "-shm", ruta + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }
}
