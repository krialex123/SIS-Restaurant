using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi04ReportesQaTests
{
    private static string CrearRutaTemporal() =>
        Path.Combine(Path.GetTempPath(), $"pos_pbi04_qa_{Guid.NewGuid():N}.db");

    private static void LimpiarArchivoTemporal(string ruta)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(ruta))
            File.Delete(ruta);
    }

    [Fact]
    public void TotalizarVentasConfirmadas_ExcluyeBorradores_YSumaConsumoReal()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_pbi04", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Cafetería");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 50.00m);
                var cafe = new Producto("Café Americano", 18.00m, stock: 20, stockMinimo: 2, categoriaId: categoria.Id);
                var jugo = new Producto("Jugo Naranja", 12.00m, stock: 20, stockMinimo: 2, categoriaId: categoria.Id);
                var torta = new Producto("Torta Chocolate", 25.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.AddRange(cafe, jugo, torta);
                ctx1.SaveChanges();

                var venta1 = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 1);
                venta1.AgregarProducto(cafe, 1);
                venta1.Confirmar("OP-PBI04-001", caja.Id);

                var venta2 = new Venta(usuario.Id, ModalidadVenta.ParaLlevar);
                venta2.AgregarProducto(jugo, 1);
                venta2.Confirmar("OP-PBI04-002", caja.Id);

                var borrador = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 2);
                borrador.AgregarProducto(torta, 1);

                ctx1.Ventas.AddRange(venta1, venta2, borrador);
                ctx1.SaveChanges();
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var confirmadas = ctx2.Ventas
                    .AsNoTracking()
                    .Include(v => v.Detalles)
                    .Where(v => v.Estado == EstadoVenta.Confirmada)
                    .ToList();

                var borradores = ctx2.Ventas
                    .AsNoTracking()
                    .Where(v => v.Estado == EstadoVenta.Borrador)
                    .ToList();

                Assert.Equal(2, confirmadas.Count);
                Assert.Equal(30.00m, confirmadas.Sum(v => v.Total));
                Assert.Single(borradores);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void SepararConsumoPropinaYVuelto_EnPagosPersistidos_NoInflaConsumoDeVenta()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaTarjetaId;
            int ventaEfectivoId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_pagos", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Bebidas");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 100.00m);
                var combo = new Producto("Combo Desayuno", 20.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
                var te = new Producto("Té Verde", 10.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.AddRange(combo, te);
                ctx1.SaveChanges();

                var ventaTarjeta = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 3);
                ventaTarjeta.AgregarProducto(combo, 1);
                ventaTarjeta.Confirmar("OP-PBI04-TARJ", caja.Id);

                var ventaEfectivo = new Venta(usuario.Id, ModalidadVenta.ParaLlevar);
                ventaEfectivo.AgregarProducto(te, 1);
                ventaEfectivo.Confirmar("OP-PBI04-EFEC", caja.Id);

                ctx1.Ventas.AddRange(ventaTarjeta, ventaEfectivo);
                ctx1.SaveChanges();
                ventaTarjetaId = ventaTarjeta.Id;
                ventaEfectivoId = ventaEfectivo.Id;

                var pagoTarjeta = Pago.RegistrarDigital(
                    ventaTarjetaId, caja.Id, usuario.Id, MetodoPago.Tarjeta,
                    consumo: 20.00m, propina: 3.00m, confirmacionManual: true, referenciaOperacion: "POS-9001");

                var pagoEfectivo = Pago.RegistrarEfectivo(
                    ventaEfectivoId, caja.Id, usuario.Id,
                    consumo: 10.00m, propina: 0.00m, recibido: 20.00m);

                ctx1.Pagos.AddRange(pagoTarjeta, pagoEfectivo);
                ctx1.SaveChanges();
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var ventaTarjeta = ctx2.Ventas.AsNoTracking().Include(v => v.Detalles).Single(v => v.Id == ventaTarjetaId);
                var pagoTarjeta = ctx2.Pagos.AsNoTracking().Single(p => p.VentaId == ventaTarjetaId);

                Assert.Equal(20.00m, ventaTarjeta.Total);
                Assert.Equal(20.00m, pagoTarjeta.MontoConsumo);
                Assert.Equal(3.00m, pagoTarjeta.MontoPropina);
                Assert.Equal(23.00m, pagoTarjeta.MontoTotal);

                var pagoEfectivo = ctx2.Pagos.AsNoTracking().Single(p => p.VentaId == ventaEfectivoId);
                Assert.Equal(10.00m, pagoEfectivo.MontoConsumo);
                Assert.Equal(10.00m, pagoEfectivo.MontoTotal);
                Assert.Equal(20.00m, pagoEfectivo.MontoRecibido);
                Assert.Equal(10.00m, pagoEfectivo.Vuelto);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void AnularVentaConfirmada_ConservaRegistroOriginal_YRegistraReembolsoConNetoCero()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("admin_pbi04", "ClaveSegura123", RolUsuario.Administrador);
                var categoria = new Categoria("Sandwiches");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 80.00m);
                var sandwich = new Producto("Sandwich Pollo", 18.00m, stock: 15, stockMinimo: 2, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.Add(sandwich);
                ctx1.SaveChanges();

                var venta = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 4);
                venta.AgregarProducto(sandwich, 1);
                venta.Confirmar("OP-PBI04-ANUL", caja.Id);
                ctx1.Ventas.Add(venta);
                ctx1.SaveChanges();
                ventaId = venta.Id;

                var ingresoVenta = CajaMovimiento.Crear(
                    caja.Id, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta,
                    MetodoPago.Efectivo, 18.00m, "Cobro venta confirmada", ventaId: ventaId);

                venta.Anular();

                var reembolso = CajaMovimiento.Crear(
                    caja.Id, usuario.Id, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Reembolso,
                    MetodoPago.Efectivo, 18.00m, "Reembolso por anulación", ventaId: ventaId,
                    observacion: "Cliente canceló pedido");

                ctx1.MovimientosCaja.AddRange(ingresoVenta, reembolso);
                ctx1.SaveChanges();
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var ventaRecuperada = ctx2.Ventas
                    .AsNoTracking()
                    .Include(v => v.Detalles)
                    .Single(v => v.Id == ventaId);

                var movimientos = ctx2.MovimientosCaja
                    .AsNoTracking()
                    .Where(m => m.VentaId == ventaId)
                    .ToList();

                decimal bruto = movimientos
                    .Where(m => m.Origen == OrigenMovimientoCaja.Venta)
                    .Sum(m => m.Monto);

                decimal reembolsos = movimientos
                    .Where(m => m.Origen == OrigenMovimientoCaja.Reembolso)
                    .Sum(m => m.Monto);

                Assert.Equal(EstadoVenta.Anulada, ventaRecuperada.Estado);
                Assert.Equal(18.00m, ventaRecuperada.Total);
                Assert.Equal(18.00m, bruto);
                Assert.Equal(18.00m, reembolsos);
                Assert.Equal(0.00m, bruto - reembolsos);
                Assert.Contains(movimientos, m => m.Origen == OrigenMovimientoCaja.Reembolso && m.Observacion == "Cliente canceló pedido");
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void CerrarCajaYReiniciar_EnArchivoTemporal_RecuperaEsperadoContadoDiferencia_YNoPermiteModificarCierre()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int cajaId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_cierre", "ClaveSegura123", RolUsuario.Cajero);
                ctx1.Usuarios.Add(usuario);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 100.00m, "Turno mañana");
                ctx1.Cajas.Add(caja);
                ctx1.SaveChanges();
                cajaId = caja.Id;

                var movEfectivoIngreso = CajaMovimiento.Crear(
                    cajaId, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta,
                    MetodoPago.Efectivo, 30.00m, "Venta efectivo");

                // Pago digital fuera de gaveta: no debe sumar al efectivo esperado.
                var movTarjetaIngreso = CajaMovimiento.Crear(
                    cajaId, usuario.Id, TipoMovimientoCaja.Ingreso, OrigenMovimientoCaja.Venta,
                    MetodoPago.Tarjeta, 20.00m, "Venta tarjeta");

                var movEfectivoEgreso = CajaMovimiento.Crear(
                    cajaId, usuario.Id, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Gasto,
                    MetodoPago.Efectivo, 10.00m, "Compra hielo");

                ctx1.MovimientosCaja.AddRange(movEfectivoIngreso, movTarjetaIngreso, movEfectivoEgreso);
                ctx1.SaveChanges();

                var movimientosTurno = ctx1.MovimientosCaja.Where(m => m.CajaId == cajaId).ToList();
                caja.Cerrar(montoContado: 115.00m, movimientosTurno, "Faltante de S/ 5.00");
                ctx1.SaveChanges();
            }

            // Simula reinicio del programa y consulta del historial de cierres.
            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx2.Database.Migrate();

                var cajaCerrada = ctx2.Cajas.Single(c => c.Id == cajaId);
                Assert.Equal(EstadoCaja.Cerrada, cajaCerrada.Estado);
                Assert.Equal(30.00m, cajaCerrada.TotalIngresosEfectivo);
                Assert.Equal(10.00m, cajaCerrada.TotalEgresosEfectivo);
                Assert.Equal(120.00m, cajaCerrada.TotalEsperado);
                Assert.Equal(115.00m, cajaCerrada.MontoContado);
                Assert.Equal(-5.00m, cajaCerrada.Diferencia);
                Assert.NotNull(cajaCerrada.FechaCierreUtc);

                // Regresión: un cierre persistido no puede volver a cerrarse ni alterarse.
                Assert.Throws<InvalidOperationException>(() =>
                    cajaCerrada.Cerrar(120.00m, Array.Empty<CajaMovimiento>()));
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }
}

