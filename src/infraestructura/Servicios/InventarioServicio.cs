using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

public sealed partial class InventarioServicio : IInventarioServicio, IGestionCatalogoServicio
{
    private readonly CafeteriaDbContext _contexto;
    private readonly AutenticacionServicio _autenticacion;

    public InventarioServicio(CafeteriaDbContext contexto, AutenticacionServicio autenticacion)
    {
        _contexto = contexto ?? throw new ArgumentNullException(nameof(contexto));
        _autenticacion = autenticacion ?? throw new ArgumentNullException(nameof(autenticacion));
    }

    public async Task<ResultadoOperacion> RegistrarMovimientoStockAsync(MovimientoStockRequest request)
    {
        if (request is null ||
            request.ProductoId <= 0 ||
            request.Cantidad <= 0 ||
            string.IsNullOrWhiteSpace(request.TipoMovimiento) ||
            string.IsNullOrWhiteSpace(request.Motivo) ||
            request.AdminUsuarioId <= 0)
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.Validacion,
                "Datos del movimiento de inventario inválidos.");
        }

        var validacionSesion = await ValidarAdministradorCatalogoAsync(
            request.SesionLocalId,
            request.AdminUsuarioId);

        if (!validacionSesion.Exitoso)
        {
            return validacionSesion;
        }

        try
        {
            TipoMovimientoStock? tipo = request.TipoMovimiento.Trim().ToUpperInvariant() switch
            {
                "ENTRADA" or "ENTRADAPRODUCTO" => TipoMovimientoStock.EntradaProducto,
                "SALIDA" or "SALIDAPRODUCTO" => TipoMovimientoStock.SalidaProducto,
                _ => null
            };

            if (tipo is null) return ResultadoOperacion.Fallo(CodigosErrorPos.Validacion, "Tipo de movimiento inválido.");

            var producto = await _contexto.Productos.FirstOrDefaultAsync(p => p.Id == request.ProductoId);
            if (producto is null)
            {
                return ResultadoOperacion.Fallo(
                    CodigosErrorPos.NoEncontrado,
                    "El producto indicado no existe.");
            }

            try
            {
                if (tipo == TipoMovimientoStock.EntradaProducto)
                    producto.ReponerStock(request.Cantidad);
                else
                    producto.DescontarStock(request.Cantidad);
            }
            catch (InvalidOperationException ex)
            {
                return ResultadoOperacion.Fallo(CodigosErrorPos.StockInsuficiente, ex.Message);
            }

            var movimiento = MovimientoStock.Crear(
                productoId: producto.Id,
                usuarioId: request.AdminUsuarioId,
                tipo: tipo.Value,
                cantidad: request.Cantidad,
                motivo: request.Motivo);

            _contexto.MovimientosStock.Add(movimiento);
            await _contexto.SaveChangesAsync();

            return ResultadoOperacion.Ok();
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo guardar el movimiento.");
        }
        finally { _contexto.ChangeTracker.Clear(); }
    }
}
