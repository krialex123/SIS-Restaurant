using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi05ComprobantesQaTests
{
    private static string CrearRutaTemporal() =>
        Path.Combine(Path.GetTempPath(), $"pos_pbi05_qa_{Guid.NewGuid():N}.db");

    private static void LimpiarArchivoTemporal(string ruta)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(ruta))
            File.Delete(ruta);
    }

    [Fact]
    public void EmitirResumenGuardado_ConLeyendaInterna_ConservaIdentificadorFechaYTotalSinRecalcular()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_pbi05", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("CafeterÃ­a");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 50.00m);
                var cafe = new Producto("CafÃ© Americano", 5.00m, stock: 20, stockMinimo: 2, categoriaId: categoria.Id);
                var sandwich = new Producto("SÃ¡ndwich Mixto", 8.00m, stock: 15, stockMinimo: 2, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.AddRange(cafe, sandwich);
                ctx1.SaveChanges();

                var venta = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 1);
                venta.AgregarProducto(cafe, 2);
                venta.AgregarProducto(sandwich, 1);
                venta.Confirmar("OP-PBI05-001", caja.Id);
                ctx1.Ventas.Add(venta);
                ctx1.SaveChanges();
                ventaId = venta.Id;

                var pago = Pago.RegistrarEfectivo(ventaId, caja.Id, usuario.Id, consumo: 18.00m, propina: 0.00m, recibido: 20.00m);
                ctx1.Pagos.Add(pago);
                ctx1.SaveChanges();

                var comprobante = Comprobante.Emitir(venta, pago, "INT-001", 1, "Cliente Demo");
                ctx1.Comprobantes.Add(comprobante);
                ctx1.SaveChanges();
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var ventaGuardada = ctx2.Ventas.AsNoTracking().Include(v => v.Detalles).Single(v => v.Id == ventaId);
                var compGuardado = ctx2.Comprobantes.AsNoTracking().Single(c => c.VentaId == ventaId);

                Assert.Equal("COMPROBANTE INTERNO - SIN VALIDEZ TRIBUTARIA", Comprobante.Leyenda);
                Assert.True(compGuardado.Idcomprobante > 0);
                Assert.Equal("INT-001-000001", compGuardado.NumeroFormateado);
                Assert.Equal(18.00m, compGuardado.Total);
                Assert.Equal(18.00m, ventaGuardada.Total);
                Assert.Equal(2, ventaGuardada.Detalles.Count);
                Assert.NotEqual(default, compGuardado.FechaEmisionUtc);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void MantenerNumeracionTrasReinicio_AsignaSiguienteNumero_YRechazaDuplicadoSerieNumero()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int usuarioId;
            int cajaId;
            int productoId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_num", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Bebidas");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();
                usuarioId = usuario.Id;

                var caja = Caja.Abrir(usuarioId, 100.00m);
                var cafe = new Producto("CafÃ© Espresso", 6.00m, stock: 30, stockMinimo: 2, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.Add(cafe);
                ctx1.SaveChanges();
                cajaId = caja.Id;
                productoId = cafe.Id;

                var venta1 = new Venta(usuarioId, ModalidadVenta.ParaLlevar);
                venta1.AgregarProducto(cafe, 1);
                venta1.Confirmar("OP-PBI05-NUM1", cajaId);
                ctx1.Ventas.Add(venta1);
                ctx1.SaveChanges();

                var pago1 = Pago.RegistrarEfectivo(venta1.Id, cajaId, usuarioId, 6.00m, 0.00m, 10.00m);
                ctx1.Pagos.Add(pago1);
                ctx1.SaveChanges();

                var comp1 = Comprobante.Emitir(venta1, pago1, "INT-001", 1);
                ctx1.Comprobantes.Add(comp1);
                ctx1.SaveChanges();
            }

            // Simula reinicio del programa abriendo un contexto nuevo contra el mismo SQLite.
            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx2.Database.Migrate();

                var cafe = ctx2.Productos.Single(p => p.Id == productoId);
                int ultimoNumero = ctx2.Comprobantes
                    .Where(c => c.Serie == "INT-001")
                    .Max(c => c.Numero);

                Assert.Equal(1, ultimoNumero);

                var venta2 = new Venta(usuarioId, ModalidadVenta.ParaLlevar);
                venta2.AgregarProducto(cafe, 1);
                venta2.Confirmar("OP-PBI05-NUM2", cajaId);
                ctx2.Ventas.Add(venta2);
                ctx2.SaveChanges();

                var pago2 = Pago.RegistrarEfectivo(venta2.Id, cajaId, usuarioId, 6.00m, 0.00m, 10.00m);
                ctx2.Pagos.Add(pago2);
                ctx2.SaveChanges();

                var comp2 = Comprobante.Emitir(venta2, pago2, "INT-001", ultimoNumero + 1);
                ctx2.Comprobantes.Add(comp2);
                ctx2.SaveChanges();

                Assert.Equal("INT-001-000002", comp2.NumeroFormateado);

                // Intento de duplicar serie-nÃºmero (INT-001, 1) debe fallar por restricciÃ³n Ãºnica en SQLite.
                var venta3 = new Venta(usuarioId, ModalidadVenta.ParaLlevar);
                venta3.AgregarProducto(cafe, 1);
                venta3.Confirmar("OP-PBI05-NUM3", cajaId);
                ctx2.Ventas.Add(venta3);
                ctx2.SaveChanges();

                var pago3 = Pago.RegistrarEfectivo(venta3.Id, cajaId, usuarioId, 6.00m, 0.00m, 10.00m);
                ctx2.Pagos.Add(pago3);
                ctx2.SaveChanges();

                var compDuplicado = Comprobante.Emitir(venta3, pago3, "INT-001", 1);
                ctx2.Comprobantes.Add(compDuplicado);
                Assert.Throws<DbUpdateException>(() => ctx2.SaveChanges());
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void ConsultarParaReimpresion_UsaMismoNumeroYSnapshot_SinDuplicarVentaNiPago()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_reimp", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Postres");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 50.00m);
                var pie = new Producto("Pie de LimÃ³n", 12.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.Add(pie);
                ctx1.SaveChanges();

                var venta = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 2);
                venta.AgregarProducto(pie, 1);
                venta.Confirmar("OP-PBI05-REIMP", caja.Id);
                ctx1.Ventas.Add(venta);
                ctx1.SaveChanges();
                ventaId = venta.Id;

                var pago = Pago.RegistrarDigital(ventaId, caja.Id, usuario.Id, MetodoPago.YapePlin, 12.00m, 0.00m, true, "YAPE-123");
                ctx1.Pagos.Add(pago);
                ctx1.SaveChanges();

                var comp = Comprobante.Emitir(venta, pago, "INT-001", 1);
                ctx1.Comprobantes.Add(comp);
                ctx1.SaveChanges();
            }

            // Dos consultas consecutivas simulando reimpresiÃ³n desde datos persistidos.
            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var consulta1 = ctx2.Comprobantes.AsNoTracking().Single(c => c.VentaId == ventaId);
                var consulta2 = ctx2.Comprobantes.AsNoTracking().Single(c => c.VentaId == ventaId);

                Assert.Equal(consulta1.NumeroFormateado, consulta2.NumeroFormateado);
                Assert.Equal(12.00m, consulta2.Total);
                Assert.Equal(1, ctx2.Ventas.Count());
                Assert.Equal(1, ctx2.Pagos.Count());
                Assert.Equal(1, ctx2.Comprobantes.Count());
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void ImpedirEmisionDeBorrador_RechazaOperacion_SinConsumirNumero()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false);
            ctx.Database.Migrate();

            var usuario = Usuario.Crear("cajero_borrador", "ClaveSegura123", RolUsuario.Cajero);
            var categoria = new Categoria("Bebidas");
            ctx.Usuarios.Add(usuario);
            ctx.Categorias.Add(categoria);
            ctx.SaveChanges();

            var caja = Caja.Abrir(usuario.Id, 50.00m);
            var jugo = new Producto("Jugo Fresa", 10.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
            ctx.Cajas.Add(caja);
            ctx.Productos.Add(jugo);
            ctx.SaveChanges();

            var borrador = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 5);
            borrador.AgregarProducto(jugo, 1);
            ctx.Ventas.Add(borrador);
            ctx.SaveChanges();

            var pagoNoConfirmado = Pago.RegistrarEfectivo(borrador.Id, caja.Id, usuario.Id, 10.00m, 0.00m, 10.00m);

            Assert.Throws<InvalidOperationException>(() =>
                Comprobante.Emitir(borrador, pagoNoConfirmado, "INT-001", 1));
            Assert.Empty(ctx.Comprobantes.ToList());
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void ConservarComprobanteTrasAnulacion_MantieneNumeroYTotalOriginales()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("admin_pbi05", "ClaveSegura123", RolUsuario.Administrador);
                var categoria = new Categoria("Sandwiches");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 50.00m);
                var club = new Producto("Club SÃ¡ndwich", 18.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.Add(club);
                ctx1.SaveChanges();

                var venta = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 3);
                venta.AgregarProducto(club, 1);
                venta.Confirmar("OP-PBI05-ANUL", caja.Id);
                ctx1.Ventas.Add(venta);
                ctx1.SaveChanges();
                ventaId = venta.Id;

                var pago = Pago.RegistrarEfectivo(ventaId, caja.Id, usuario.Id, 18.00m, 0.00m, 20.00m);
                ctx1.Pagos.Add(pago);
                ctx1.SaveChanges();

                var comp = Comprobante.Emitir(venta, pago, "INT-001", 1);
                ctx1.Comprobantes.Add(comp);
                ctx1.SaveChanges();

                venta.Anular();
                ctx1.SaveChanges();
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var ventaAnulada = ctx2.Ventas.AsNoTracking().Single(v => v.Id == ventaId);
                var compConservado = ctx2.Comprobantes.AsNoTracking().Single(c => c.VentaId == ventaId);

                Assert.Equal(EstadoVenta.Anulada, ventaAnulada.Estado);
                Assert.Equal("INT-001-000001", compConservado.NumeroFormateado);
                Assert.Equal(18.00m, compConservado.Total);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }
}
