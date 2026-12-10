using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;

namespace PosCafeteria.Infraestructura.Persistencia;

// Implementacion de almacenamiento mediante EF Core y SQLite.
public sealed class AlmacenPosSqlite
{
    private readonly CafeteriaDbContext _contexto;

    public AlmacenPosSqlite(CafeteriaDbContext contexto)
    {
        _contexto = contexto
            ?? throw new ArgumentNullException(nameof(contexto));
    }

    // ==========================================
    // TRANSACCIONES
    // ==========================================

    public async Task EjecutarEnTransaccionAsync(Func<Task> accion)
    {
        ArgumentNullException.ThrowIfNull(accion);

        await using var transaccion =
            await _contexto.Database.BeginTransactionAsync();

        try
        {
            await accion();

            await _contexto.SaveChangesAsync();

            await transaccion.CommitAsync();
        }
        catch
        {
            try
            {
                await transaccion.RollbackAsync();
            }
            finally
            {
                _contexto.ChangeTracker.Clear();
            }

            throw;
        }
    }

    private void VerificarTransaccion()
    {
        if (_contexto.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "La operacion requiere una transaccion activa.");
        }
    }

    // Metodo interno para guardar entidades.
    private async Task GuardarEntidadAsync<T>(
        DbSet<T> conjunto,
        T entidad) where T : class
    {
        ArgumentNullException.ThrowIfNull(entidad);

        VerificarTransaccion();

        conjunto.Add(entidad);

        await _contexto.SaveChangesAsync();
    }

    // ==========================================
    // USUARIOS
    // ==========================================

    public Task<Usuario?> ObtenerUsuarioPorIdAsync(int usuarioId)
    {
        return _contexto.Usuarios
            .FirstOrDefaultAsync(u => u.Id == usuarioId);
    }

    public Task<Usuario?> ObtenerUsuarioPorNombreAsync(
        string nombreUsuario)
    {
        return _contexto.Usuarios
            .FirstOrDefaultAsync(u =>
                EF.Functions.Collate(
                    u.NombreUsuario, "NOCASE") == nombreUsuario);
    }

    public async Task<IReadOnlyList<Usuario>> ListarUsuariosAsync()
    {
        return await _contexto.Usuarios.ToListAsync();
    }

    public Task AgregarUsuarioAsync(Usuario usuario)
    {
        return GuardarEntidadAsync(_contexto.Usuarios, usuario);
    }

    // ==========================================
    // CATALOGO E INVENTARIO
    // ==========================================

    public async Task<IReadOnlyList<Producto>> ListarProductosAsync()
    {
        return await _contexto.Productos.ToListAsync();
    }

    public async Task<IReadOnlyDictionary<int, string>>
        ObtenerNombresCategoriasAsync()
    {
        return await _contexto.Categorias
            .ToDictionaryAsync(c => c.Id, c => c.Nombre);
    }

    public Task<Producto?> ObtenerProductoPorIdAsync(int productoId)
    {
        return _contexto.Productos
            .FirstOrDefaultAsync(p => p.Id == productoId);
    }

    public Task AgregarMovimientoStockAsync(
        MovimientoStock movimiento)
    {
        return GuardarEntidadAsync(
            _contexto.MovimientosStock, movimiento);
    }

    // ==========================================
    // CAJAS Y MOVIMIENTOS
    // ==========================================

    public Task<Caja?> ObtenerCajaPorIdAsync(int cajaId)
    {
        return _contexto.Cajas
            .FirstOrDefaultAsync(c => c.Id == cajaId);
    }

    public Task<Caja?> ObtenerCajaAbiertaPorUsuarioAsync(
        int usuarioId)
    {
        return _contexto.Cajas
            .FirstOrDefaultAsync(c =>
                c.UsuarioId == usuarioId &&
                c.Estado == EstadoCaja.Abierta);
    }

    public async Task<IReadOnlyList<CajaMovimiento>>
        ListarMovimientosCajaAsync(int cajaId)
    {
        return await _contexto.MovimientosCaja
            .Where(m => m.CajaId == cajaId)
            .ToListAsync();
    }

    public Task AgregarCajaAsync(Caja caja)
    {
        return GuardarEntidadAsync(_contexto.Cajas, caja);
    }

    public Task AgregarMovimientoCajaAsync(
        CajaMovimiento movimiento)
    {
        return GuardarEntidadAsync(
            _contexto.MovimientosCaja, movimiento);
    }

    // ==========================================
    // VENTAS Y BORRADORES
    // ==========================================

    public Task<Venta?> ObtenerVentaPorIdAsync(int ventaId)
    {
        return _contexto.Ventas
            .Include(v => v.Detalles)
            .FirstOrDefaultAsync(v => v.Id == ventaId);
    }

    public Task<Venta?> ObtenerVentaPorOperacionAsync(
        string identificadorOperacion)
    {
        return _contexto.Ventas
            .Include(v => v.Detalles)
            .FirstOrDefaultAsync(v =>
                v.IdentificadorOperacion != null &&
                EF.Functions.Collate(
                    v.IdentificadorOperacion, "NOCASE")
                == identificadorOperacion);
    }

    public async Task<IReadOnlyList<Venta>>
        ListarBorradoresPorUsuarioAsync(int usuarioId)
    {
        return await _contexto.Ventas
            .Include(v => v.Detalles)
            .Where(v =>
                v.UsuarioId == usuarioId &&
                v.Estado == EstadoVenta.Borrador)
            .ToListAsync();
    }

    public Task AgregarVentaAsync(Venta venta)
    {
        return GuardarEntidadAsync(_contexto.Ventas, venta);
    }

    // ==========================================
    // PAGOS
    // ==========================================

    public Task<Pago?> ObtenerPagoPorVentaIdAsync(int ventaId)
    {
        return _contexto.Pagos
            .FirstOrDefaultAsync(p => p.VentaId == ventaId);
    }

    public Task AgregarPagoAsync(Pago pago)
    {
        return GuardarEntidadAsync(_contexto.Pagos, pago);
    }

    // ==========================================
    // COMPROBANTES
    // ==========================================

    public Task<Comprobante?> ObtenerComprobantePorVentaIdAsync(
        int ventaId)
    {
        return _contexto.Comprobantes
            .FirstOrDefaultAsync(c => c.VentaId == ventaId);
    }

    public async Task<int> ObtenerSiguienteNumeroComprobanteAsync(
        string serie)
    {
        VerificarTransaccion();

        int? ultimoNumero = await _contexto.Comprobantes
            .Where(c =>
                EF.Functions.Collate(c.Serie, "NOCASE") == serie)
            .MaxAsync(c => (int?)c.Numero);

        return checked((ultimoNumero ?? 0) + 1);
    }

    public Task AgregarComprobanteAsync(Comprobante comprobante)
    {
        return GuardarEntidadAsync(
            _contexto.Comprobantes, comprobante);
    }

    // ==========================================
    // CLIENTES
    // ==========================================

    public Task<Cliente?> ObtenerClientePorIdAsync(int clienteId)
    {
        return _contexto.Clientes
            .FirstOrDefaultAsync(c => c.Id == clienteId);
    }

    public async Task<IReadOnlyList<Cliente>> ListarClientesAsync()
    {
        return await _contexto.Clientes.ToListAsync();
    }

    public Task AgregarClienteAsync(Cliente cliente)
    {
        return GuardarEntidadAsync(_contexto.Clientes, cliente);
    }

    // ==========================================
    // CONSULTAS PARA REPORTES
    // ==========================================

    public async Task<IReadOnlyList<Venta>> ListarVentasAsync()
    {
        return await _contexto.Ventas
            .Include(v => v.Detalles)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<Pago>> ListarPagosAsync()
    {
        return await _contexto.Pagos.ToListAsync();
    }
}