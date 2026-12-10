using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class AlmacenPosSqliteTests : IDisposable
{
    private readonly string _carpeta;
    private readonly string _rutaDb;

    private readonly int _usuarioId;
    private readonly int _productoId;
    private readonly int _cajaId;
    private readonly int _ventaId;

    private readonly string _operacion =
        Guid.NewGuid().ToString("D");

    public AlmacenPosSqliteTests()
    {
        _carpeta = Path.Combine(
            Path.GetTempPath(),
            "AlmacenPosSqliteTests",
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(_carpeta);

        _rutaDb = Path.Combine(_carpeta, "pruebas.db");

        using var contexto = CrearContexto();

        contexto.Database.Migrate();

        var usuario = Usuario.Crear(
            "cajero_pruebas",
            "ClaveSegura123!",
            RolUsuario.Cajero);

        var categoria = new Categoria("Bebidas");

        contexto.Usuarios.Add(usuario);
        contexto.Categorias.Add(categoria);
        contexto.SaveChanges();

        var producto = new Producto(
            "Cafe",
            5.00m,
            stock: 20,
            stockMinimo: 1,
            categoriaId: categoria.Id);

        var caja = Caja.Abrir(usuario.Id, 100m);

        contexto.Productos.Add(producto);
        contexto.Cajas.Add(caja);
        contexto.SaveChanges();

        var venta = new Venta(
            usuario.Id,
            ModalidadVenta.ParaLlevar);

        venta.AgregarProducto(producto, 2);

        contexto.Ventas.Add(venta);
        contexto.SaveChanges();

        _usuarioId = usuario.Id;
        _productoId = producto.Id;
        _cajaId = caja.Id;
        _ventaId = venta.Id;
    }

    private CafeteriaDbContext CrearContexto()
    {
        return ConexionSqlite.CrearContexto(
            rutaArchivo: _rutaDb,
            cargarDemo: false);
    }

    private async Task RegistrarCobroAsync(
        CafeteriaDbContext contexto)
    {
        var venta = await contexto.Ventas
            .Include(v => v.Detalles)
            .SingleAsync(v => v.Id == _ventaId);

        var producto = await contexto.Productos
            .SingleAsync(p => p.Id == _productoId);

        venta.Confirmar(_operacion, _cajaId);

        producto.DescontarStock(2);

        var movimientoStock = MovimientoStock.Crear(
            _productoId,
            _usuarioId,
            TipoMovimientoStock.SalidaProducto,
            2,
            "Venta de prueba",
            _ventaId);

        contexto.MovimientosStock.Add(movimientoStock);

        var pago = Pago.RegistrarEfectivo(
            _ventaId,
            _cajaId,
            _usuarioId,
            10m,
            0m,
            20m);

        contexto.Pagos.Add(pago);

        // Guardado intermedio dentro de la transaccion.
        await contexto.SaveChangesAsync();

        var comprobante = Comprobante.Emitir(
            venta,
            pago,
            "INT-001",
            1);

        contexto.Comprobantes.Add(comprobante);

        var movimientoCaja = CajaMovimiento.Crear(
            _cajaId,
            _usuarioId,
            TipoMovimientoCaja.Ingreso,
            OrigenMovimientoCaja.Venta,
            MetodoPago.Efectivo,
            10m,
            "Cobro de prueba",
            _ventaId);

        contexto.MovimientosCaja.Add(movimientoCaja);
    }

    [Fact]
    public async Task Transaccion_GuardaCobroCompleto_TrasReabrir()
    {
        using (var contexto = CrearContexto())
        {
            var almacen = new AlmacenPosSqlite(contexto);

            await almacen.EjecutarEnTransaccionAsync(
                () => RegistrarCobroAsync(contexto));
        }

        // Reabrimos la base de datos.
        VerificarCobroGuardado();
    }

    [Fact]
    public async Task Transaccion_SiFalla_RevierteTodoYPermiteReintento()
    {
        using (var contexto = CrearContexto())
        {
            var almacen = new AlmacenPosSqlite(contexto);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => almacen.EjecutarEnTransaccionAsync(async () =>
                {
                    await RegistrarCobroAsync(contexto);

                    // Forzamos el guardado antes del fallo.
                    await contexto.SaveChangesAsync();

                    throw new InvalidOperationException(
                        "Fallo simulado durante el cobro");
                }));

            Assert.Equal(
                "Fallo simulado durante el cobro",
                error.Message);

            Assert.Empty(contexto.ChangeTracker.Entries());

            // Verificamos el rollback desde otro contexto.
            using (var lectura = CrearContexto())
            {
                var venta = lectura.Ventas
                    .Include(v => v.Detalles)
                    .Single();

                Assert.Equal(EstadoVenta.Borrador, venta.Estado);
                Assert.Single(venta.Detalles);

                Assert.Empty(lectura.Pagos);
                Assert.Empty(lectura.Comprobantes);
                Assert.Empty(lectura.MovimientosStock);
                Assert.Empty(lectura.MovimientosCaja);

                Assert.Equal(
                    20,
                    lectura.Productos.Single().Stock);
            }

            // Reintentamos usando el mismo adaptador,
            // recuperando nuevamente las entidades.
            await almacen.EjecutarEnTransaccionAsync(
                () => RegistrarCobroAsync(contexto));
        }

        VerificarCobroGuardado();
    }

    private void VerificarCobroGuardado()
    {
        using var contexto = CrearContexto();

        var venta = contexto.Ventas
            .Include(v => v.Detalles)
            .Single();

        Assert.Equal(_ventaId, venta.Id);
        Assert.Equal(_operacion, venta.IdentificadorOperacion);
        Assert.NotEqual(EstadoVenta.Borrador, venta.Estado);
        Assert.Equal(10m, venta.Total);

        var detalle = Assert.Single(venta.Detalles);

        Assert.Equal(2, detalle.Cantidad);

        var pago = Assert.Single(contexto.Pagos);

        Assert.Equal(_ventaId, pago.VentaId);
        Assert.Equal(10m, pago.MontoTotal);
        Assert.Equal(10m, pago.Vuelto);

        var comprobante = Assert.Single(
            contexto.Comprobantes);

        Assert.Equal(_ventaId, comprobante.VentaId);
        Assert.Equal(10m, comprobante.Total);

        var producto = Assert.Single(contexto.Productos);

        Assert.Equal(18, producto.Stock);

        Assert.Single(contexto.MovimientosStock);
        Assert.Single(contexto.MovimientosCaja);
    }



    

    [Fact]
    public async Task Transaccion_ComprobanteDuplicado_RevierteTodaLaOperacion()
    {
        using (var contexto = CrearContexto())
        {
            var almacen = new AlmacenPosSqlite(contexto);

            await Assert.ThrowsAsync<DbUpdateException>(
                () => almacen.EjecutarEnTransaccionAsync(async () =>
                {
                    await RegistrarCobroAsync(contexto);

                    await contexto.SaveChangesAsync();

                    var venta = await contexto.Ventas
                        .Include(v => v.Detalles)
                        .SingleAsync(v => v.Id == _ventaId);

                    var pago = await contexto.Pagos
                        .SingleAsync(p => p.VentaId == _ventaId);

                    // Intentamos guardar un comprobante duplicado.
                    var duplicado = Comprobante.Emitir(
                        venta,
                        pago,
                        "INT-001",
                        1);

                    contexto.Comprobantes.Add(duplicado);

                    await contexto.SaveChangesAsync();
                }));

            Assert.Empty(contexto.ChangeTracker.Entries());
        }

        // Verificamos que se revirtio toda la operacion.
        using var lectura = CrearContexto();

        var ventaRecuperada = lectura.Ventas
            .Include(v => v.Detalles)
            .Single();

        Assert.Equal(EstadoVenta.Borrador, ventaRecuperada.Estado);
        Assert.Null(ventaRecuperada.IdentificadorOperacion);
        Assert.Single(ventaRecuperada.Detalles);

        Assert.Empty(lectura.Pagos);
        Assert.Empty(lectura.Comprobantes);
        Assert.Empty(lectura.MovimientosStock);
        Assert.Empty(lectura.MovimientosCaja);

        Assert.Equal(20, lectura.Productos.Single().Stock);
    }

        [Fact]
    public async Task Consultas_RecuperanCobroCompleto_TrasReabrir()
    {
        // Guardamos una operacion completa.
        using (var contexto = CrearContexto())
        {
            var almacen = new AlmacenPosSqlite(contexto);

            await almacen.EjecutarEnTransaccionAsync(
                () => RegistrarCobroAsync(contexto));
        }

        // Reabrimos la base de datos.
        using var lectura = CrearContexto();

        var almacenLectura = new AlmacenPosSqlite(lectura);

        // Consultar producto.
        var producto = await almacenLectura
            .ObtenerProductoPorIdAsync(_productoId);

        Assert.NotNull(producto);
        Assert.Equal(18, producto.Stock);

        // Consultar venta por ID.
        var venta = await almacenLectura
            .ObtenerVentaPorIdAsync(_ventaId);

        Assert.NotNull(venta);
        Assert.Equal(10m, venta.Total);
        Assert.Single(venta.Detalles);

        // Consultar venta por identificador de operacion.
        var ventaPorOperacion = await almacenLectura
            .ObtenerVentaPorOperacionAsync(_operacion);

        Assert.NotNull(ventaPorOperacion);
        Assert.Equal(_ventaId, ventaPorOperacion.Id);

        // Consultar pago.
        var pago = await almacenLectura
            .ObtenerPagoPorVentaIdAsync(_ventaId);

        Assert.NotNull(pago);
        Assert.Equal(10m, pago.MontoTotal);

        // Consultar comprobante.
        var comprobante = await almacenLectura
            .ObtenerComprobantePorVentaIdAsync(_ventaId);

        Assert.NotNull(comprobante);
        Assert.Equal(10m, comprobante.Total);

        // Consultar una operacion inexistente.
        var inexistente = await almacenLectura
            .ObtenerVentaPorOperacionAsync(
                Guid.NewGuid().ToString("D"));

        Assert.Null(inexistente);
    }

    private async Task RegistrarCobroConAdaptadorAsync(
    AlmacenPosSqlite almacen)
{
    var venta = await almacen.ObtenerVentaPorIdAsync(_ventaId);
    Assert.NotNull(venta);

    var producto = await almacen.ObtenerProductoPorIdAsync(_productoId);
    Assert.NotNull(producto);

    venta.Confirmar(_operacion, _cajaId);

    producto.DescontarStock(2);

    // Registrar movimiento de stock.
    await almacen.AgregarMovimientoStockAsync(
        MovimientoStock.Crear(
            _productoId,
            _usuarioId,
            TipoMovimientoStock.SalidaProducto,
            2,
            "Venta mediante adaptador",
            _ventaId));

    // Registrar pago.
    var pago = Pago.RegistrarEfectivo(
        _ventaId,
        _cajaId,
        _usuarioId,
        10m,
        0m,
        20m);

    await almacen.AgregarPagoAsync(pago);

    Assert.True(pago.Id > 0);

    // Obtener numeracion del comprobante.
    int numero = await almacen
        .ObtenerSiguienteNumeroComprobanteAsync("INT-001");

    Assert.Equal(1, numero);

    // Registrar comprobante.
    var comprobante = Comprobante.Emitir(
        venta,
        pago,
        "INT-001",
        numero);

    await almacen.AgregarComprobanteAsync(comprobante);

    Assert.True(comprobante.Idcomprobante > 0);

    // Registrar movimiento de caja.
    await almacen.AgregarMovimientoCajaAsync(
        CajaMovimiento.Crear(
            _cajaId,
            _usuarioId,
            TipoMovimientoCaja.Ingreso,
            OrigenMovimientoCaja.Venta,
            MetodoPago.Efectivo,
            10m,
            "Cobro mediante adaptador",
            _ventaId));
}

[Fact]
public async Task Adaptador_GuardaCobroCompleto_TrasReabrir()
{
    using (var contexto = CrearContexto())
    {
        var almacen = new AlmacenPosSqlite(contexto);

        await almacen.EjecutarEnTransaccionAsync(
            () => RegistrarCobroConAdaptadorAsync(almacen));
    }

    VerificarCobroGuardado();
}

    [Fact]
    public async Task Adaptador_SiFalla_RevierteTodosLosRegistros()
    {
        using (var contexto = CrearContexto())
        {
            var almacen = new AlmacenPosSqlite(contexto);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => almacen.EjecutarEnTransaccionAsync(async () =>
                {
                    await RegistrarCobroConAdaptadorAsync(almacen);

                    throw new InvalidOperationException(
                        "Fallo simulado mediante adaptador");
                }));

            Assert.Empty(contexto.ChangeTracker.Entries());
        }

        using var lectura = CrearContexto();

        var venta = await lectura.Ventas
            .Include(v => v.Detalles)
            .SingleAsync();

        Assert.Equal(EstadoVenta.Borrador, venta.Estado);
        Assert.Null(venta.IdentificadorOperacion);
        Assert.Single(venta.Detalles);

        Assert.Empty(lectura.Pagos);
        Assert.Empty(lectura.Comprobantes);
        Assert.Empty(lectura.MovimientosStock);
        Assert.Empty(lectura.MovimientosCaja);

        Assert.Equal(20, lectura.Productos.Single().Stock);
    }

    public void Dispose()
    {
        if (Directory.Exists(_carpeta))
        {
            Directory.Delete(_carpeta, recursive: true);
        }
    }
}