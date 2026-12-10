using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi08CajaQaTests
{
    private static string CrearRutaTemporal() =>
        Path.Combine(Path.GetTempPath(), $"pos_pbi08_qa_{Guid.NewGuid():N}.db");

    private static void LimpiarArchivoTemporal(string ruta)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(ruta))
            File.Delete(ruta);
    }

    [Fact]
    public void AperturaConMontoNegativo_RechazaOperacion()
    {
        Assert.Throws<ArgumentException>(() => Caja.Abrir(usuarioId: 1, montoInicial: -0.01m));
    }

    [Fact]
    public void EsperadoSinCanalesDigitales_Calcula145YExcluye80DigitalesDeGaveta()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false);
            ctx.Database.Migrate();

            var usuario = Usuario.Crear("cajero_esp", "ClaveSegura123", RolUsuario.Cajero);
            ctx.Usuarios.Add(usuario);
            ctx.SaveChanges();

            var caja = Caja.Abrir(usuario.Id, montoInicial: 100.00m);
            ctx.Cajas.Add(caja);
            ctx.SaveChanges();

            var movimientos = new[]
            {
                CajaMovimiento.Crear(caja.Id, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta, MetodoPago.Efectivo, 50.00m, "Venta efectivo"),
                CajaMovimiento.Crear(caja.Id, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Propina, MetodoPago.Efectivo, 5.00m, "Propina efectivo"),
                CajaMovimiento.Crear(caja.Id, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.IngresoManual, MetodoPago.Efectivo, 10.00m, "Ingreso manual"),
                CajaMovimiento.Crear(caja.Id, usuario.Id, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Gasto, MetodoPago.Efectivo, 8.00m, "Egreso menor"),
                CajaMovimiento.Crear(caja.Id, usuario.Id, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Reembolso, MetodoPago.Efectivo, 12.00m, "Reembolso efectivo"),
                CajaMovimiento.Crear(caja.Id, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta, MetodoPago.YapePlin, 80.00m, "Venta digital")
            };

            var (ingresos, egresos, esperado) = caja.CalcularTotalesEfectivo(movimientos);

            Assert.Equal(65.00m, ingresos);
            Assert.Equal(20.00m, egresos);
            Assert.Equal(145.00m, esperado);
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void EscenarioAdicional_Apertura50VentaEfectivo10ConVuelto10YAnulacionReembolso10_DejaEsperado50()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false);
            ctx.Database.Migrate();

            var admin = Usuario.Crear("admin_pbi08", "ClaveSegura123", RolUsuario.Administrador);
            var cat = new Categoria("Cafés");
            ctx.Usuarios.Add(admin);
            ctx.Categorias.Add(cat);
            ctx.SaveChanges();

            var caja = Caja.Abrir(admin.Id, 50.00m);
            var prod = new Producto("Espresso", 10.00m, stock: 10, stockMinimo: 1, categoriaId: cat.Id);
            ctx.Cajas.Add(caja);
            ctx.Productos.Add(prod);
            ctx.SaveChanges();

            var venta = new Venta(admin.Id, ModalidadVenta.ParaLlevar);
            venta.AgregarProducto(prod, 1);
            venta.Confirmar("OP-PBI08-ESC-ADIC", caja.Id);
            ctx.Ventas.Add(venta);
            ctx.SaveChanges();

            var pago = Pago.RegistrarEfectivo(venta.Id, caja.Id, admin.Id, 10.00m, 0.00m, 20.00m);
            ctx.Pagos.Add(pago);
            ctx.MovimientosCaja.Add(CajaMovimiento.Crear(
                caja.Id, admin.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta,
                MetodoPago.Efectivo, pago.MontoConsumo, "Cobro venta efectivo", venta.Id));
            ctx.SaveChanges();

            Assert.Equal(10.00m, pago.Vuelto);
            var antesAnular = caja.CalcularTotalesEfectivo(ctx.MovimientosCaja.Where(m => m.CajaId == caja.Id).ToList());
            Assert.Equal(60.00m, antesAnular.Esperado);

            venta.Anular();
            ctx.MovimientosCaja.Add(CajaMovimiento.Crear(
                caja.Id, admin.Id, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Reembolso,
                MetodoPago.Efectivo, pago.MontoTotal, "Reembolso por anulación", venta.Id));
            ctx.SaveChanges();

            var despuesAnular = caja.CalcularTotalesEfectivo(ctx.MovimientosCaja.Where(m => m.CajaId == caja.Id).ToList());
            Assert.Equal(50.00m, despuesAnular.Esperado);

            var ventaHistorial = ctx.Ventas.Single(v => v.Id == venta.Id);
            Assert.Equal(EstadoVenta.Anulada, ventaHistorial.Estado);
            Assert.Equal(10.00m, ventaHistorial.Total);
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void CierreInmutableTrasReinicio_ConservaDiferenciaNegativa2_YRechazaSegundoCierre()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int cajaId;
            using (var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx.Database.Migrate();

                var usuario = Usuario.Crear("cajero_cierre", "ClaveSegura123", RolUsuario.Cajero);
                ctx.Usuarios.Add(usuario);
                ctx.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 100.00m);
                ctx.Cajas.Add(caja);
                ctx.SaveChanges();
                cajaId = caja.Id;

                var movs = new[]
                {
                    CajaMovimiento.Crear(cajaId, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta, MetodoPago.Efectivo, 55.00m, "Ventas efectivo"),
                    CajaMovimiento.Crear(cajaId, usuario.Id, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Gasto, MetodoPago.Efectivo, 10.00m, "Gasto menor")
                };
                ctx.MovimientosCaja.AddRange(movs);
                ctx.SaveChanges();

                caja.Cerrar(montoContado: 143.00m, movs, "Cierre de turno");
                ctx.SaveChanges();
            }

            using (var ctxReinicio = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var cajaRecuperada = ctxReinicio.Cajas.Single(c => c.Id == cajaId);
                var movsRecuperados = ctxReinicio.MovimientosCaja.Where(m => m.CajaId == cajaId).ToList();

                Assert.Equal(EstadoCaja.Cerrada, cajaRecuperada.Estado);
                Assert.Equal(145.00m, cajaRecuperada.TotalEsperado);
                Assert.Equal(143.00m, cajaRecuperada.MontoContado);
                Assert.Equal(-2.00m, cajaRecuperada.Diferencia);
                Assert.NotNull(cajaRecuperada.FechaCierreUtc);

                Assert.Throws<InvalidOperationException>(() =>
                    cajaRecuperada.Cerrar(145.00m, movsRecuperados, "Intento de reedición"));
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void AnulacionTotalEnDominio_ConservaVentaAnulada_YRechazaSegundaAnulacion()
    {
        var venta = new Venta(usuarioId: 1, ModalidadVenta.Local, numeroMesa: 2);
        venta.AgregarDetalle(1, 2, 7.50m, "Capuchino");
        venta.Confirmar("OP-PBI08-ANUL-1", cajaId: 1);

        venta.Anular();

        Assert.Equal(EstadoVenta.Anulada, venta.Estado);
        Assert.Equal(15.00m, venta.Total);
        Assert.Throws<InvalidOperationException>(() => venta.Anular());
    }

    [Fact]
    public void AnularVentaDeTurnoCerrado_PreservaCierreOriginal_YRegistraAjusteEnTurnoActualTrasReinicio()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int turnoOriginalId;
            int turnoActualId;
            int ventaId;

            using (var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx.Database.Migrate();

                var admin = Usuario.Crear("admin_turnos", "ClaveSegura123", RolUsuario.Administrador);
                var cat = new Categoria("Postres");
                ctx.Usuarios.Add(admin);
                ctx.Categorias.Add(cat);
                ctx.SaveChanges();

                var turno1 = Caja.Abrir(admin.Id, 100.00m);
                var prod = new Producto("Cheesecake", 15.00m, stock: 5, stockMinimo: 1, categoriaId: cat.Id);
                ctx.Cajas.Add(turno1);
                ctx.Productos.Add(prod);
                ctx.SaveChanges();
                turnoOriginalId = turno1.Id;

                var venta = new Venta(admin.Id, ModalidadVenta.Local, numeroMesa: 1);
                venta.AgregarProducto(prod, 1);
                venta.Confirmar("OP-PBI08-TURNO-1", turno1.Id);
                ctx.Ventas.Add(venta);
                ctx.SaveChanges();
                ventaId = venta.Id;

                var movVenta = CajaMovimiento.Crear(
                    turno1.Id, admin.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta,
                    MetodoPago.Efectivo, 15.00m, "Venta turno 1", venta.Id);
                ctx.MovimientosCaja.Add(movVenta);
                ctx.SaveChanges();

                turno1.Cerrar(115.00m, new[] { movVenta }, "Cierre turno 1");
                ctx.SaveChanges();

                var turno2 = Caja.Abrir(admin.Id, 50.00m);
                ctx.Cajas.Add(turno2);
                ctx.SaveChanges();
                turnoActualId = turno2.Id;

                venta.Anular();
                ctx.MovimientosCaja.Add(CajaMovimiento.Crear(
                    turno2.Id, admin.Id, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Reembolso,
                    MetodoPago.Efectivo, 15.00m, "Ajuste por anulación de turno cerrado",
                    ventaId: venta.Id, referencia: $"TurnoOriginal:{turno1.Id}"));
                ctx.SaveChanges();
            }

            using (var ctxReinicio = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var turno1Recuperado = ctxReinicio.Cajas.Single(c => c.Id == turnoOriginalId);
                var turno2Recuperado = ctxReinicio.Cajas.Single(c => c.Id == turnoActualId);
                var movsTurno2 = ctxReinicio.MovimientosCaja.Where(m => m.CajaId == turnoActualId).ToList();

                Assert.Equal(EstadoCaja.Cerrada, turno1Recuperado.Estado);
                Assert.Equal(115.00m, turno1Recuperado.TotalEsperado);
                Assert.Equal(115.00m, turno1Recuperado.MontoContado);
                Assert.Equal(0.00m, turno1Recuperado.Diferencia);

                var ajuste = Assert.Single(movsTurno2);
                Assert.Equal(ventaId, ajuste.VentaId);
                Assert.Equal($"TurnoOriginal:{turnoOriginalId}", ajuste.Referencia);
                Assert.Equal(35.00m, turno2Recuperado.CalcularTotalesEfectivo(movsTurno2).Esperado);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void ReembolsoDigitalYRollbackSqlite_NoDisminuyeEsperadoEfectivo_YRollbackRevierteAnulacion()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int cajaId;
            int ventaId;
            int usuarioId;

            using (var ctxSetup = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctxSetup.Database.Migrate();

                var admin = Usuario.Crear("admin_dig", "ClaveSegura123", RolUsuario.Administrador);
                var cat = new Categoria("Bebidas");
                ctxSetup.Usuarios.Add(admin);
                ctxSetup.Categorias.Add(cat);
                ctxSetup.SaveChanges();
                usuarioId = admin.Id;

                var caja = Caja.Abrir(admin.Id, 100.00m);
                var prod = new Producto("Jugo Natural", 12.00m, stock: 10, stockMinimo: 1, categoriaId: cat.Id);
                ctxSetup.Cajas.Add(caja);
                ctxSetup.Productos.Add(prod);
                ctxSetup.SaveChanges();
                cajaId = caja.Id;

                var venta = new Venta(admin.Id, ModalidadVenta.ParaLlevar);
                venta.AgregarProducto(prod, 1);
                venta.Confirmar("OP-PBI08-TARJ-1", caja.Id);
                ctxSetup.Ventas.Add(venta);
                ctxSetup.SaveChanges();
                ventaId = venta.Id;
            }

            using (var ctxFail = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                using var tx = ctxFail.Database.BeginTransaction();
                var venta = ctxFail.Ventas.Single(v => v.Id == ventaId);
                venta.Anular();
                ctxFail.MovimientosCaja.Add(CajaMovimiento.Crear(
                    cajaId, usuarioId, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Reembolso,
                    MetodoPago.Tarjeta, 12.00m, "Reembolso tarjeta", ventaId, referencia: "EXT-TARJ-001"));
                ctxFail.SaveChanges();

                tx.Rollback();
            }

            using (var ctxVerify = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var venta = ctxVerify.Ventas.Single(v => v.Id == ventaId);
                Assert.Equal(EstadoVenta.Confirmada, venta.Estado);
                Assert.Empty(ctxVerify.MovimientosCaja.Where(m => m.CajaId == cajaId).ToList());
            }

            using (var ctxOk = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var caja = ctxOk.Cajas.Single(c => c.Id == cajaId);
                var venta = ctxOk.Ventas.Single(v => v.Id == ventaId);
                venta.Anular();
                ctxOk.MovimientosCaja.Add(CajaMovimiento.Crear(
                    cajaId, usuarioId, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Reembolso,
                    MetodoPago.Tarjeta, 12.00m, "Reembolso tarjeta", ventaId, referencia: "EXT-TARJ-001"));
                ctxOk.SaveChanges();

                var movs = ctxOk.MovimientosCaja.Where(m => m.CajaId == cajaId).ToList();
                Assert.Equal(100.00m, caja.CalcularTotalesEfectivo(movs).Esperado);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }
}

