using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;

namespace PosCafeteria.Infraestructura.Servicios;

// Extiende el servicio EF de inventario de Brayan; usa la misma base de Alexander.
public sealed partial class InventarioServicio
{
    public async Task<ResultadoOperacion<IReadOnlyList<ProductoCatalogoDto>>> ConsultarCatalogoAsync(
        FiltroCatalogoRequest filtro)
    {
        ArgumentNullException.ThrowIfNull(filtro);
        var consulta = _contexto.Productos.AsNoTracking();
        if (filtro.SoloActivos) consulta = consulta.Where(p => p.Activo);
        if (filtro.CategoriaId.HasValue)
            consulta = consulta.Where(p => p.CategoriaId == filtro.CategoriaId.Value);
        var productos = await consulta.ToListAsync();
        var categorias = await _contexto.Categorias.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Nombre);
        IEnumerable<Producto> filtrados = productos;
        if (!string.IsNullOrWhiteSpace(filtro.TextoBusqueda))
        {
            string texto = filtro.TextoBusqueda.Trim();
            filtrados = filtrados.Where(p => p.Nombre.Contains(texto, StringComparison.OrdinalIgnoreCase));
        }
        var datos = filtrados.OrderBy(p => p.Nombre, StringComparer.OrdinalIgnoreCase)
            .Select(p => new ProductoCatalogoDto(p.Id, p.Nombre, p.CategoriaId ?? 0,
                p.CategoriaId.HasValue && categorias.TryGetValue(p.CategoriaId.Value, out var nombre)
                    ? nombre : "Sin categoría", p.Precio, p.Stock, p.Activo, null)).ToList();
        return ResultadoOperacion<IReadOnlyList<ProductoCatalogoDto>>.Ok(datos);
    }

    public async Task<ResultadoOperacion<IReadOnlyList<CategoriaCatalogoDto>>> ListarCategoriasAsync()
    {
        var datos = await _contexto.Categorias.AsNoTracking().Where(c => c.Activa)
            .OrderBy(c => c.Nombre).Select(c => new CategoriaCatalogoDto(c.Id, c.Nombre)).ToListAsync();
        return ResultadoOperacion<IReadOnlyList<CategoriaCatalogoDto>>.Ok(datos);
    }

    private async Task<ResultadoOperacion> ValidarAdministradorCatalogoAsync(Guid sesionId, int usuarioId)
    {
        var sesion = _autenticacion.ValidarSesionAdministrativaActiva(sesionId, usuarioId);
        if (!sesion.Exitoso) return sesion;
        bool vigente = await _contexto.Usuarios.AsNoTracking().AnyAsync(u =>
            u.Id == usuarioId && u.Activo && u.Rol == RolUsuario.Administrador);
        return vigente ? ResultadoOperacion.Ok() : ResultadoOperacion.Fallo(
            CodigosErrorPos.PermisoInsuficiente, "El administrador ya no está activo o no tiene permisos.");
    }

    public async Task<ResultadoOperacion<int>> GuardarProductoAsync(GuardarProductoCatalogoRequest request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Nombre) ||
            (request.ProductoId.HasValue && request.ProductoId.Value <= 0))
            return ResultadoOperacion<int>.Fallo(CodigosErrorPos.Validacion, "Datos del producto inválidos.");
        var permiso = await ValidarAdministradorCatalogoAsync(request.SesionLocalId, request.AdminUsuarioId);
        if (!permiso.Exitoso) return ResultadoOperacion<int>.Fallo(permiso.Error!.Codigo, permiso.Error.Mensaje);
        if (request.CategoriaId.HasValue && !await _contexto.Categorias.AsNoTracking()
            .AnyAsync(c => c.Id == request.CategoriaId.Value && c.Activa))
            return ResultadoOperacion<int>.Fallo(CodigosErrorPos.Validacion, "La categoría no existe o está inactiva.");
        // Validación de precio/nombre mediante la entidad de dominio.
        try
        {
            var datos = new Producto(request.Nombre, request.PrecioFinal, 0, 0, request.CategoriaId);
            Producto producto;
            if (request.ProductoId.HasValue)
            {
                var existente = await _contexto.Productos.FirstOrDefaultAsync(p => p.Id == request.ProductoId.Value);
                if (existente is null) return ResultadoOperacion<int>.Fallo(CodigosErrorPos.NoEncontrado, "Producto no encontrado.");
                producto = existente;
                producto.Nombre = datos.Nombre;
                producto.Precio = datos.Precio;
                producto.CategoriaId = datos.CategoriaId;
            }
            else
            {
                producto = datos;
                _contexto.Productos.Add(producto);
            }
            producto.Activo = request.Activo;
            await _contexto.SaveChangesAsync();
            return ResultadoOperacion<int>.Ok(producto.Id);
        }
        catch (ArgumentException ex)
        {
            return ResultadoOperacion<int>.Fallo(CodigosErrorPos.Validacion, ex.Message);
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion<int>.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo guardar el producto.");
        }
        finally { _contexto.ChangeTracker.Clear(); }
    }

    public async Task<ResultadoOperacion> CambiarEstadoProductoAsync(EstadoProductoCatalogoRequest request)
    {
        if (request is null || request.ProductoId <= 0)
            return ResultadoOperacion.Fallo(CodigosErrorPos.Validacion, "Producto inválido.");
        var permiso = await ValidarAdministradorCatalogoAsync(request.SesionLocalId, request.AdminUsuarioId);
        if (!permiso.Exitoso) return permiso;
        try
        {
            var producto = await _contexto.Productos.FirstOrDefaultAsync(p => p.Id == request.ProductoId);
            if (producto is null) return ResultadoOperacion.Fallo(CodigosErrorPos.NoEncontrado, "Producto no encontrado.");
            producto.Activo = request.Activo;
            await _contexto.SaveChangesAsync();
            return ResultadoOperacion.Ok();
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo actualizar el producto.");
        }
        finally { _contexto.ChangeTracker.Clear(); }
    }
}
