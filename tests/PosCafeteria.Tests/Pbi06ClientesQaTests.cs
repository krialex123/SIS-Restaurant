using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi06ClientesQaTests
{
    private static string CrearRutaTemporal() =>
        Path.Combine(Path.GetTempPath(), $"pos_pbi06_qa_{Guid.NewGuid():N}.db");

    private static void LimpiarArchivoTemporal(string ruta)
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(ruta))
            File.Delete(ruta);
    }

    [Fact]
    public void VentaAPublicoGeneral_NoCreaClienteNiDniFicticio_YPermiteContinuarAlCobro()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_pbi06_pg", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Cafetería");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 50.00m);
                var cafe = new Producto("Café Pasado", 6.00m, stock: 20, stockMinimo: 2, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.Add(cafe);
                ctx1.SaveChanges();

                var venta = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 1);
                venta.AgregarProducto(cafe, 2);
                venta.Confirmar("OP-PBI06-PG", caja.Id);
                ctx1.Ventas.Add(venta);
                ctx1.SaveChanges();
                ventaId = venta.Id;

                var pago = Pago.RegistrarEfectivo(ventaId, caja.Id, usuario.Id, 12.00m, 0.00m, 20.00m);
                ctx1.Pagos.Add(pago);
                ctx1.SaveChanges();

                var comp = Comprobante.Emitir(venta, pago, "INT-001", 1);
                ctx1.Comprobantes.Add(comp);
                ctx1.SaveChanges();
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var ventaGuardada = ctx2.Ventas.AsNoTracking().Single(v => v.Id == ventaId);
                var compGuardado = ctx2.Comprobantes.AsNoTracking().Single(c => c.VentaId == ventaId);

                Assert.Null(ventaGuardada.ClienteId);
                Assert.Empty(ctx2.Clientes.ToList());
                Assert.Equal(EstadoVenta.Confirmada, ventaGuardada.Estado);
                Assert.Equal(12.00m, compGuardado.Total);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void RegistrarConsumidorValido_SinDatosOpcionales_PersisteTrasReinicio()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int clienteId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var cliente = new Cliente("María Quispe", TipoDocumentoCliente.Dni, "72179625", telefono: null);
                ctx1.Clientes.Add(cliente);
                ctx1.SaveChanges();
                clienteId = cliente.Id;
            }

            // Simula reinicio de la aplicación reabriendo SQLite desde cero.
            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var clienteRecuperado = ctx2.Clientes.AsNoTracking().Single(c => c.Id == clienteId);

                Assert.Equal("María Quispe", clienteRecuperado.Nombre);
                Assert.Equal(TipoDocumentoCliente.Dni, clienteRecuperado.TipoDocumento);
                Assert.Equal("72179625", clienteRecuperado.NumeroDocumento);
                Assert.Null(clienteRecuperado.Telefono);
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void RechazarDocumentoIncorrecto_RucDe10DigitosYDniInvalido_NoGuardaCliente()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            using var ctx = ConexionSqlite.CrearContexto(ruta, cargarDemo: false);
            ctx.Database.Migrate();

            Assert.Throws<ArgumentException>(() =>
                new Cliente("Empresa Demo SAC", TipoDocumentoCliente.Ruc, "2012345678"));

            Assert.Throws<ArgumentException>(() =>
                new Cliente("Cliente Inválido", TipoDocumentoCliente.Dni, "1234567"));

            Assert.Empty(ctx.Clientes.ToList());
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void RetiroParaLlevar_SinDireccionNiClienteRegistrado_PermiteConfirmar()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_llevar", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Bebidas");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 50.00m);
                var capuccino = new Producto("Capuccino", 9.00m, stock: 15, stockMinimo: 2, categoriaId: categoria.Id);
                ctx1.Cajas.Add(caja);
                ctx1.Productos.Add(capuccino);
                ctx1.SaveChanges();

                var venta = new Venta(usuario.Id, ModalidadVenta.ParaLlevar);
                venta.AgregarProducto(capuccino, 1);
                venta.Confirmar("OP-PBI06-LLEVAR", caja.Id);
                ctx1.Ventas.Add(venta);
                ctx1.SaveChanges();
                ventaId = venta.Id;
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var ventaGuardada = ctx2.Ventas.AsNoTracking().Single(v => v.Id == ventaId);

                Assert.Equal(ModalidadVenta.ParaLlevar, ventaGuardada.Modalidad);
                Assert.Null(ventaGuardada.ClienteId);
                Assert.Equal(EstadoVenta.Confirmada, ventaGuardada.Estado);
                Assert.Empty(ctx2.Clientes.ToList());
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }

    [Fact]
    public void HistorialIndependienteDelCliente_EditarNombrePosteriormente_NoAlteraComprobanteConfirmado()
    {
        string ruta = CrearRutaTemporal();
        try
        {
            int ventaId;
            int clienteId;

            using (var ctx1 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                ctx1.Database.Migrate();

                var usuario = Usuario.Crear("cajero_hist", "ClaveSegura123", RolUsuario.Cajero);
                var categoria = new Categoria("Postres");
                ctx1.Usuarios.Add(usuario);
                ctx1.Categorias.Add(categoria);
                ctx1.SaveChanges();

                var caja = Caja.Abrir(usuario.Id, 50.00m);
                var torta = new Producto("Torta Chocolate", 14.00m, stock: 10, stockMinimo: 1, categoriaId: categoria.Id);
                var cliente = new Cliente("Carlos Mendoza", TipoDocumentoCliente.Dni, "45678912");
                ctx1.Cajas.Add(caja);
                ctx1.Productos.Add(torta);
                ctx1.Clientes.Add(cliente);
                ctx1.SaveChanges();
                clienteId = cliente.Id;

                var venta = new Venta(usuario.Id, ModalidadVenta.Local, numeroMesa: 4);
                venta.AsignarCliente(clienteId);
                venta.AgregarProducto(torta, 1);
                venta.Confirmar("OP-PBI06-HIST", caja.Id);
                ctx1.Ventas.Add(venta);
                ctx1.SaveChanges();
                ventaId = venta.Id;

                var pago = Pago.RegistrarEfectivo(ventaId, caja.Id, usuario.Id, 14.00m, 0.00m, 20.00m);
                ctx1.Pagos.Add(pago);
                ctx1.SaveChanges();

                var comp = Comprobante.Emitir(venta, pago, "INT-001", 1, cliente.Nombre);
                ctx1.Comprobantes.Add(comp);
                ctx1.SaveChanges();

                // Se modifica el nombre del cliente después de confirmada la venta.
                cliente.Nombre = "Carlos Mendoza Editado";
                ctx1.SaveChanges();
            }

            using (var ctx2 = ConexionSqlite.CrearContexto(ruta, cargarDemo: false))
            {
                var clienteActual = ctx2.Clientes.AsNoTracking().Single(c => c.Id == clienteId);
                var ventaGuardada = ctx2.Ventas.Single(v => v.Id == ventaId);
                var compGuardado = ctx2.Comprobantes.AsNoTracking().Single(c => c.VentaId == ventaId);

                Assert.Equal("Carlos Mendoza Editado", clienteActual.Nombre);
                Assert.Equal("Carlos Mendoza", compGuardado.ClienteNombre);
                Assert.Throws<InvalidOperationException>(() => ventaGuardada.AsignarCliente(null));
            }
        }
        finally
        {
            LimpiarArchivoTemporal(ruta);
        }
    }
}