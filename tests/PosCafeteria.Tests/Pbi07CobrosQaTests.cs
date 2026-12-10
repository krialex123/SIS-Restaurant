using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi07CobrosQaTests
{
    private static string CrearRutaTemporal() =>
        Path.Combine(Path.GetTempPath(), $"pos_pbi07_qa_{Guid.NewGuid():N}.db");

    private static void LimpiarArchivoTemporal(string ruta)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(ruta))
            File.Delete(ruta);
    }

    [Fact]
    public void DescuentoSobreConsumoBruto_18Con10PorCiento_CalculaConsumoNeto1620()
    {
        var venta = new Venta(usuarioId: 1, ModalidadVenta.Local, numeroMesa: 1);
        venta.AgregarDetalle(1, 2, 9.00m, "Café Especial"); // Bruto = 18.00
        venta.AplicarDescuento(10m);    // 10% -> 16.20

        Assert.Equal(18.00m, venta.SubtotalBruto);
        Assert.Equal(16.20m, venta.Total);
    }

    [Fact]
    public void EfectivoConVuelto_SinPropinaAutomatica_CalculaVueltoExactoYMantienePropinaEnCero()
    {
        var pago = Pago.RegistrarEfectivo(
            ventaId: 1,
            cajaId: 1,
            usuarioId: 1,
            consumo: 16.20m,
            propina: 0.00m,
            recibido: 20.00m);

        Assert.Equal(16.20m, pago.MontoConsumo);
        Assert.Equal(0.00m, pago.MontoPropina);
        Assert.Equal(16.20m, pago.MontoTotal);
        Assert.Equal(20.00m, pago.MontoRecibido);
        Assert.Equal(3.80m, pago.Vuelto);
    }

    [Fact]
    public void EfectivoInsuficiente_IncluyendoPropina_RechazaCobro()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Pago.RegistrarEfectivo(
                ventaId: 1,
                cajaId: 1,
                usuarioId: 1,
                consumo: 16.20m,
                propina: 2.00m,
                recibido: 18.00m));
    }

    [Fact]
    public void DigitalExactoYConfirmado_SeparaConsumoYPropina_SinVueltoDigital()
    {
        var pago = Pago.RegistrarDigital(
            ventaId: 1,
            cajaId: 1,
            usuarioId: 1,
            metodo: MetodoPago.YapePlin,
            consumo: 16.20m,
            propina: 2.00m,
            confirmacionManual: true,
            referenciaOperacion: "YAPE-998877");

        Assert.Equal(MetodoPago.YapePlin, pago.Metodo);
        Assert.Equal(16.20m, pago.MontoConsumo);
        Assert.Equal(2.00m, pago.MontoPropina);
        Assert.Equal(18.20m, pago.MontoTotal);
        Assert.Equal(18.20m, pago.MontoRecibido);
        Assert.Equal(0.00m, pago.Vuelto);
        Assert.True(pago.ConfirmacionManualDigital);
    }

    [Fact]
    public void DigitalSinConfirmacionManual_RechazaOperacion()
    {
        Assert.Throws<InvalidOperationException>(() =>
            Pago.RegistrarDigital(
                ventaId: 1,
                cajaId: 1,
                usuarioId: 1,
                metodo: MetodoPago.Tarjeta,
                consumo: 16.20m,
                propina: 2.00m,
                confirmacionManual: false));
    }

    [Fact]
    public void DescuentoFueraDeRango_RechazaOperacionYSinAlterarImporte()
    {
        var cafe = new Producto("CafÃ© Americano", 10.00m, stock: 10, stockMinimo: 1, categoriaId: 1);
        var venta = new Venta(usuarioId: 1, ModalidadVenta.ParaLlevar);
        venta.AgregarDetalle(1, 1, 10.00m, "Café Americano");

        Assert.Throws<ArgumentException>(() => venta.AplicarDescuento(-5m));
        Assert.Throws<ArgumentException>(() => venta.AplicarDescuento(105m));
        Assert.Equal(0m, venta.Descuento);
        Assert.Equal(10.00m, venta.Total);
    }

    [Fact]
    public void ConsumoCero_SoloAdministradorAutorizaSinCobro_YRechazaCajero()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false);
            ctx.Database.Migrate();

            var admin = Usuario.Crear("admin_cero", "ClaveSegura123", RolUsuario.Administrador);
            var categoria = new Categoria("CortesÃ­a");
            ctx.Usuarios.Add(admin);
            ctx.Categorias.Add(categoria);
            ctx.SaveChanges();

            var caja = Caja.Abrir(admin.Id, 50.00m);
            var te = new Producto("TÃ© Verde", 8.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
            ctx.Cajas.Add(caja);
            ctx.Productos.Add(te);
            ctx.SaveChanges();

            var venta = new Venta(admin.Id, ModalidadVenta.Local, numeroMesa: 1);
            venta.AgregarProducto(te, 1);
            venta.AplicarDescuento(100m);
            venta.Confirmar("OP-PBI07-CERO", caja.Id);
            ctx.Ventas.Add(venta);
            ctx.SaveChanges();

            Assert.Throws<UnauthorizedAccessException>(() =>
                Pago.RegistrarSinCobro(venta.Id, caja.Id, admin.Id, RolUsuario.Cajero));

            var pagoCero = Pago.RegistrarSinCobro(venta.Id, caja.Id, admin.Id, RolUsuario.Administrador);
            ctx.Pagos.Add(pagoCero);
            ctx.SaveChanges();

            var comp = Comprobante.Emitir(venta, pagoCero, "INT-001", 1);
            ctx.Comprobantes.Add(comp);
            ctx.SaveChanges();

            Assert.Equal(0.00m, venta.Total);
            Assert.Equal(MetodoPago.SinCobroAutorizado, pagoCero.Metodo);
            Assert.Equal(0.00m, pagoCero.MontoTotal);
            Assert.Equal(0.00m, pagoCero.MontoPropina);
            Assert.Equal(0.00m, comp.Total);
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void FalloYReintentoAtomicos_RollbackNoDejaRegistrosParciales_YCommitEvitaDuplicadoDeOperacion()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int usuarioId;
            int cajaId;
            int productoId;

            using (var ctxSetup = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctxSetup.Database.Migrate();

                var usuario = Usuario.Crear("cajero_atom", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Bebidas");
                ctxSetup.Usuarios.Add(usuario);
                ctxSetup.Categorias.Add(categoria);
                ctxSetup.SaveChanges();
                usuarioId = usuario.Id;

                var caja = Caja.Abrir(usuarioId, 100.00m);
                var cafe = new Producto("CafÃ© Latte", 10.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
                ctxSetup.Cajas.Add(caja);
                ctxSetup.Productos.Add(cafe);
                ctxSetup.SaveChanges();
                cajaId = caja.Id;
                productoId = cafe.Id;
            }

            // 1) Fallo intermedio con rollback: no debe quedar venta, pago ni comprobante.
            using (var ctxFail = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                using var tx = ctxFail.Database.BeginTransaction();
                var cafe = ctxFail.Productos.Single(p => p.Id == productoId);

                var venta = new Venta(usuarioId, ModalidadVenta.ParaLlevar);
                venta.AgregarProducto(cafe, 1);
                venta.Confirmar("OP-PBI07-ATOM-1", cajaId);
                ctxFail.Ventas.Add(venta);
                ctxFail.SaveChanges();

                var pago = Pago.RegistrarEfectivo(venta.Id, cajaId, usuarioId, 10.00m, 0.00m, 20.00m);
                ctxFail.Pagos.Add(pago);
                ctxFail.SaveChanges();

                tx.Rollback();
            }

            using (var ctxVerifyFail = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                Assert.Empty(ctxVerifyFail.Ventas.ToList());
                Assert.Empty(ctxVerifyFail.Pagos.ToList());
                Assert.Empty(ctxVerifyFail.Comprobantes.ToList());
            }

            // 2) Reintento exitoso con commit y bloqueo de operaciÃ³n duplicada.
            using (var ctxOk = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                using var tx = ctxOk.Database.BeginTransaction();
                var cafe = ctxOk.Productos.Single(p => p.Id == productoId);

                var venta = new Venta(usuarioId, ModalidadVenta.ParaLlevar);
                venta.AgregarProducto(cafe, 1);
                venta.Confirmar("OP-PBI07-ATOM-1", cajaId);
                ctxOk.Ventas.Add(venta);
                ctxOk.SaveChanges();

                var pago = Pago.RegistrarEfectivo(venta.Id, cajaId, usuarioId, 10.00m, 0.00m, 20.00m);
                ctxOk.Pagos.Add(pago);
                ctxOk.SaveChanges();

                var comp = Comprobante.Emitir(venta, pago, "INT-001", 1);
                ctxOk.Comprobantes.Add(comp);
                ctxOk.SaveChanges();

                tx.Commit();
            }

            using (var ctxDup = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                Assert.Equal(1, ctxDup.Ventas.Count());
                Assert.Equal(1, ctxDup.Pagos.Count());
                Assert.Equal(1, ctxDup.Comprobantes.Count());

                var cafe = ctxDup.Productos.Single(p => p.Id == productoId);
                var ventaDuplicada = new Venta(usuarioId, ModalidadVenta.ParaLlevar);
                ventaDuplicada.AgregarProducto(cafe, 1);
                ventaDuplicada.Confirmar("OP-PBI07-ATOM-1", cajaId);
                ctxDup.Ventas.Add(ventaDuplicada);

                Assert.Throws<DbUpdateException>(() => ctxDup.SaveChanges());
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }
}


