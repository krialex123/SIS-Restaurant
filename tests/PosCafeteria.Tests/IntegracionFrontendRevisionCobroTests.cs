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

public class IntegracionFrontendRevisionCobroTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParaLlevar_PublicoGeneral_Permite_Cobrar_Directo_O_Desde_Borrador(bool guardarAntes)
    {
        string carpeta = Path.Combine(Path.GetTempPath(), $"pos_llevar_{Guid.NewGuid():N}");
        Directory.CreateDirectory(carpeta);
        string ruta = Path.Combine(carpeta, "pos.db");
        try
        {
            await using var ctx = ConexionSqlite.CrearContexto(ruta);
            await ctx.Database.MigrateAsync();
            var producto = new Producto("Cafe QA", 5m, 20);
            ctx.Productos.Add(producto);
            ctx.Usuarios.Add(Usuario.Crear("qa", "Prueba-123456", RolUsuario.Cajero));
            await ctx.SaveChangesAsync();
            var auth = new AutenticacionServicio(ctx);
            var sesion = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
            var caja = await new AperturaCajaSqliteServicio(ruta, auth).AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, 100m), sesion);
            Assert.True(caja.Exitoso, caja.Error?.Mensaje);
            var lineas = new[] { new LineaCobroLocal(producto.Id, 2, 5m) };
            int? borradorId = null;
            if (guardarAntes)
            {
                var borradores = new BorradoresLocalSqliteServicio(ruta, auth);
                var guardado = await borradores.GuardarAsync(null, null, true, lineas, sesion);
                Assert.True(guardado.Exitoso, guardado.Error?.Mensaje);
                borradorId = guardado.Valor;
                var listado = await borradores.ListarAsync(sesion);
                Assert.True(listado.Exitoso, listado.Error?.Mensaje);
                var borrador = Assert.Single(listado.Valor!).Borrador;
                Assert.True(borrador.EsParaLlevar);
                Assert.Null(borrador.ClienteId);
                Assert.Equal(20, (await ctx.Productos.AsNoTracking().SingleAsync()).Stock);
            }
            var cobro = new CobroLocalSqliteServicio(ruta, auth);
            var req = new CobroLocalRequest(Guid.NewGuid(), caja.Valor, null, true, lineas, 10m,
                new DatosCobroRequest("Efectivo", 0m, 0m, 15m, false), borradorId);
            var resultado = await cobro.ConfirmarCobroLocalAsync(req, sesion);
            Assert.True(resultado.Exitoso, resultado.Error?.Mensaje);
            Assert.Equal(5m, resultado.Valor!.Vuelto);
            var venta = await ctx.Ventas.AsNoTracking().SingleAsync();
            Assert.Equal(ModalidadVenta.ParaLlevar, venta.Modalidad);
            Assert.Equal(EstadoVenta.Confirmada, venta.Estado);
            Assert.Null(venta.ClienteId);
            Assert.Empty(await ctx.Clientes.AsNoTracking().ToListAsync());
            Assert.Equal("Público general", (await ctx.Comprobantes.AsNoTracking().SingleAsync()).ClienteNombre);
            Assert.Equal(18, (await ctx.Productos.AsNoTracking().SingleAsync()).Stock);
            Assert.Equal(1, await ctx.Pagos.CountAsync());
            Assert.Equal(1, await ctx.MovimientosCaja.CountAsync());
        }
        finally
        {
            Directory.Delete(carpeta, recursive: true);
        }
    }

    [Theory]
    [InlineData("Efectivo")]
    [InlineData("Yape / Plin")]
    [InlineData("Tarjeta")]
    public async Task Respuesta_Perdida_Recupera_Mismo_Cobro_Tras_Reinicio_Sin_Duplicar(string metodo)
    {
        string carpeta = Path.Combine(Path.GetTempPath(), $"pos_recuperar_{Guid.NewGuid():N}");
        Directory.CreateDirectory(carpeta);
        string ruta = Path.Combine(carpeta, "pos.db");
        Guid op = Guid.NewGuid();
        VentaConfirmadaDto original;
        OperacionCobroPendiente pendiente;
        try
        {
            using (var registro = new RegistroCobroPendienteArchivo(ruta))
            await using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                await ctx.Database.MigrateAsync();
                var producto = new Producto("Cafe QA", 5m, 20);
                ctx.Productos.Add(producto);
                ctx.Usuarios.Add(Usuario.Crear("qa", "Prueba-123456", RolUsuario.Cajero));
                ctx.Usuarios.Add(Usuario.Crear("otro", "Prueba-123456", RolUsuario.Cajero));
                await ctx.SaveChangesAsync();
                var auth = new AutenticacionServicio(ctx);
                var sesion = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var caja = await new AperturaCajaSqliteServicio(ruta, auth).AbrirTurnoAsync(new AbrirTurnoRequest(sesion.UsuarioId, 100m), sesion);
                Assert.True(caja.Exitoso);
                pendiente = new OperacionCobroPendiente(op, sesion.UsuarioId);
                registro.Guardar(pendiente);
                Assert.Throws<InvalidOperationException>(() => registro.Guardar(new OperacionCobroPendiente(Guid.NewGuid(), sesion.UsuarioId)));
                var svc = new CobroLocalSqliteServicio(ruta, auth);
                var noExiste = await svc.RecuperarCobroLocalAsync(op, sesion);
                Assert.Equal(CodigosErrorPos.NoEncontrado, noExiste.Error?.Codigo);
                Assert.Equal(pendiente, registro.Leer());
                var req = new CobroLocalRequest(op, caja.Valor, null, true,
                    new[] { new LineaCobroLocal(producto.Id, 1, 5m) }, 5m,
                    new DatosCobroRequest(metodo, 0m, 0m, metodo == "Efectivo" ? 10m : 5m, metodo != "Efectivo"));
                var respuesta = await svc.ConfirmarCobroLocalAsync(req, sesion);
                Assert.True(respuesta.Exitoso, respuesta.Error?.Mensaje);
                original = respuesta.Valor!;
                // Simular que el frontend no recibió la respuesta: no eliminar el registro pendiente.
                // Se desechan el servicio, la sesión y el contexto; se reabre el registro después.
            }
            using (var registro = new RegistroCobroPendienteArchivo(ruta))
            await using (var ctx = ConexionSqlite.CrearContexto(ruta))
            {
                Assert.Equal(pendiente, registro.Leer());
                var auth = new AutenticacionServicio(ctx);
                var sesion = (await auth.IniciarSesionAsync(new CredencialesIngreso("qa", "Prueba-123456"))).Valor!;
                var otro = (await auth.IniciarSesionAsync(new CredencialesIngreso("otro", "Prueba-123456"))).Valor!;
                var svc = new CobroLocalSqliteServicio(ruta, auth);
                Assert.Equal(CodigosErrorPos.NoAutorizado, (await svc.RecuperarCobroLocalAsync(op, otro)).Error?.Codigo);
                var resultado = await svc.RecuperarCobroLocalAsync(registro.Leer()!.OperacionId, sesion);
                Assert.True(resultado.Exitoso, resultado.Error?.Mensaje);
                var recuperado = resultado.Valor!;
                Assert.Equal(original, recuperado.Venta);
                Assert.Equal("Público general", recuperado.ClienteNombre);
                Assert.Equal(metodo, recuperado.MetodoPago);
                Assert.Equal("Cafe QA", Assert.Single(recuperado.Lineas).NombreProducto);
                var repetido = await svc.RecuperarCobroLocalAsync(op, sesion);
                Assert.True(repetido.Exitoso);
                Assert.Equal(original, repetido.Valor!.Venta);
                Assert.Equal(1, await ctx.Ventas.CountAsync());
                Assert.Equal(1, await ctx.Pagos.CountAsync());
                Assert.Equal(1, await ctx.Comprobantes.CountAsync());
                Assert.Equal(1, await ctx.MovimientosStock.CountAsync());
                Assert.Equal(metodo == "Efectivo" ? 1 : 0, await ctx.MovimientosCaja.CountAsync());
                Assert.Equal(19, (await ctx.Productos.AsNoTracking().SingleAsync()).Stock);
                registro.Eliminar(pendiente);
                Assert.Null(registro.Leer());
            }
        }
        finally
        {
            Directory.Delete(carpeta, recursive: true);
        }
    }
}
