using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi09UsuariosQaTests
{
    private static string CrearRutaTemporal() =>
        Path.Combine(Path.GetTempPath(), $"pos_pbi09_qa_{Guid.NewGuid():N}.db");

    private static void LimpiarArchivoTemporal(string ruta)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(ruta))
            File.Delete(ruta);
    }

    [Fact]
    public void BaseNuevaSinUsuariosDemo_AltaPrimerAdministrador_PersisteHashConSalYSinTextoPlano()
    {
        string ruta = CrearRutaTemporal();
        const string clavePlano = "AdminSeguro#2026";

        try
        {
            using (var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx.Database.Migrate();

                // Sin usuarios demo precargados en una base limpia
                Assert.Empty(ctx.Usuarios.ToList());

                var admin = Usuario.Crear("Admin_Principal", clavePlano, RolUsuario.Administrador);
                ctx.Usuarios.Add(admin);
                ctx.SaveChanges();
            }

            using (var ctxReinicio = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var admin = Assert.Single(ctxReinicio.Usuarios.ToList());
                Assert.Equal("admin_principal", admin.NombreUsuario);
                Assert.Equal(RolUsuario.Administrador, admin.Rol);
                Assert.True(admin.Activo);

                // Verificación de ausencia de texto plano y formato sal:hash (PBKDF2)
                Assert.DoesNotContain(clavePlano, admin.Password, StringComparison.Ordinal);
                var partes = admin.Password.Split(':');
                Assert.Equal(2, partes.Length);
                Assert.Equal(16, Convert.FromBase64String(partes[0]).Length);
                Assert.Equal(32, Convert.FromBase64String(partes[1]).Length);

                Assert.True(admin.VerificarPassword(clavePlano));
                Assert.False(admin.VerificarPassword("ClaveIncorrecta#1"));
                Assert.False(admin.VerificarPassword(admin.Password));
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void MismaContrasenaEnDosUsuarios_GeneraSalYHashDistintos_YRechazaClaveCorta()
    {
        const string clave = "PasswordIgual123";
        var u1 = Usuario.Crear("cajero1", clave, RolUsuario.Cajero);
        var u2 = Usuario.Crear("cajero2", clave, RolUsuario.Cajero);

        Assert.NotEqual(u1.Password, u2.Password);
        Assert.True(u1.VerificarPassword(clave));
        Assert.True(u2.VerificarPassword(clave));

        Assert.Throws<ArgumentException>(() => Usuario.Crear("cajero3", "12345", RolUsuario.Cajero));
    }

    [Fact]
    public void NombreUsuarioDuplicadoEnSqlite_RechazaPorIndiceUnico()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false);
            ctx.Database.Migrate();

            ctx.Usuarios.Add(Usuario.Crear("OperadorUno", "ClaveSegura123", RolUsuario.Cajero));
            ctx.SaveChanges();

            ctx.Usuarios.Add(Usuario.Crear("  operadoruno  ", "OtraClave456", RolUsuario.Administrador));
            Assert.Throws<DbUpdateException>(() => ctx.SaveChanges());
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void BorradorPersistidoTrasReinicio_SeConservaSinMoverStockNiCaja()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaBorradorId;
            int productoId;

            using (var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx.Database.Migrate();

                var cajero = Usuario.Crear("cajero_borrador", "ClaveSegura123", RolUsuario.Cajero);
                var cat = new Categoria("Cafés");
                ctx.Usuarios.Add(cajero);
                ctx.Categorias.Add(cat);
                ctx.SaveChanges();

                var prod = new Producto("Latte", 12.00m, stock: 10, stockMinimo: 2, categoriaId: cat.Id);
                ctx.Productos.Add(prod);
                ctx.SaveChanges();
                productoId = prod.Id;

                var borrador = new Venta(cajero.Id, ModalidadVenta.Local, numeroMesa: 4);
                borrador.AgregarProducto(prod, 2);
                ctx.Ventas.Add(borrador);
                ctx.SaveChanges();
                ventaBorradorId = borrador.Id;
            }

            // Tras reinicio el borrador sigue disponible sin haber descontado stock ni registrado caja
            using (var ctxReinicio = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var borrador = ctxReinicio.Ventas.Include(v => v.Detalles).Single(v => v.Id == ventaBorradorId);
                var prod = ctxReinicio.Productos.Single(p => p.Id == productoId);

                Assert.Equal(EstadoVenta.Borrador, borrador.Estado);
                Assert.Equal(24.00m, borrador.Total);
                Assert.Single(borrador.Detalles);
                Assert.Equal(10, prod.Stock);
                Assert.Empty(ctxReinicio.MovimientosCaja.ToList());
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void ConfiguracionTasaNegocio_CambioDe18A10Punto5_NoAlteraVentaHistoricaConfirmada()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaHistoricaId;
            int negocioId;

            using (var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx.Database.Migrate();

                var admin = Usuario.Crear("admin_cfg", "ClaveSegura123", RolUsuario.Administrador);
                var cat = new Categoria("Bebidas");
                var negocio = new Negocio
                {
                    NombreNegocio = "Café de Mamá Oli",
                    Ruc = "20123456789",
                    TasaImpuesto = 18.00m
                };
                ctx.Usuarios.Add(admin);
                ctx.Categorias.Add(cat);
                ctx.Negocios.Add(negocio);
                ctx.SaveChanges();
                negocioId = negocio.Id;

                var caja = Caja.Abrir(admin.Id, 50.00m);
                var prod = new Producto("Americano", 10.00m, stock: 20, stockMinimo: 2, categoriaId: cat.Id);
                ctx.Cajas.Add(caja);
                ctx.Productos.Add(prod);
                ctx.SaveChanges();

                var venta = new Venta(admin.Id, ModalidadVenta.ParaLlevar);
                venta.AgregarProducto(prod, 2);
                venta.Confirmar("OP-PBI09-CFG-1", caja.Id);
                ctx.Ventas.Add(venta);
                ctx.SaveChanges();
                ventaHistoricaId = venta.Id;

                // Administrador actualiza la tasa interna a 10.5% para nuevas operaciones
                negocio.TasaImpuesto = 10.50m;
                ctx.SaveChanges();
            }

            using (var ctxReinicio = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var negocio = ctxReinicio.Negocios.Single(n => n.Id == negocioId);
                var ventaHistorica = ctxReinicio.Ventas.Include(v => v.Detalles).Single(v => v.Id == ventaHistoricaId);

                Assert.Equal(10.50m, negocio.TasaImpuesto);
                Assert.Equal(EstadoVenta.Confirmada, ventaHistorica.Estado);
                Assert.Equal(20.00m, ventaHistorica.Total);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void DesactivarUsuarioConHistorial_PersisteInactivoYConservaReferenciasHistoricas()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int cajeroId;
            int ventaId;

            using (var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx.Database.Migrate();

                var cajero = Usuario.Crear("cajero_hist", "ClaveSegura123", RolUsuario.Cajero);
                var cat = new Categoria("Postres");
                ctx.Usuarios.Add(cajero);
                ctx.Categorias.Add(cat);
                ctx.SaveChanges();
                cajeroId = cajero.Id;

                var caja = Caja.Abrir(cajero.Id, 40.00m);
                var prod = new Producto("Brownie", 8.00m, stock: 10, stockMinimo: 1, categoriaId: cat.Id);
                ctx.Cajas.Add(caja);
                ctx.Productos.Add(prod);
                ctx.SaveChanges();

                var venta = new Venta(cajero.Id, ModalidadVenta.Local, numeroMesa: 2);
                venta.AgregarProducto(prod, 1);
                venta.Confirmar("OP-PBI09-HIST-1", caja.Id);
                ctx.Ventas.Add(venta);
                ctx.SaveChanges();
                ventaId = venta.Id;

                cajero.Desactivar();
                ctx.SaveChanges();
            }

            using (var ctxReinicio = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var cajero = ctxReinicio.Usuarios.Single(u => u.Id == cajeroId);
                var venta = ctxReinicio.Ventas.Single(v => v.Id == ventaId);

                Assert.False(cajero.Activo);
                Assert.Equal(cajeroId, venta.UsuarioId);
                Assert.Equal(EstadoVenta.Confirmada, venta.Estado);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }
}

