using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PosCafeteria.Dominio.Contratos;

// Extensiones del contrato de consulta existente. No reemplazan ContratosPos.cs.
public sealed record CategoriaCatalogoDto(int Id, string Nombre);
public sealed record GuardarProductoCatalogoRequest(
    int? ProductoId, string Nombre, decimal PrecioFinal, int? CategoriaId,
    bool Activo, int AdminUsuarioId, Guid SesionLocalId);
public sealed record EstadoProductoCatalogoRequest(
    int ProductoId, bool Activo, int AdminUsuarioId, Guid SesionLocalId);

public interface IGestionCatalogoServicio : ICatalogoServicio
{
    Task<ResultadoOperacion<IReadOnlyList<CategoriaCatalogoDto>>> ListarCategoriasAsync();
    Task<ResultadoOperacion<int>> GuardarProductoAsync(GuardarProductoCatalogoRequest request);
    Task<ResultadoOperacion> CambiarEstadoProductoAsync(EstadoProductoCatalogoRequest request);
}

public interface ISesionLocalServicio : IAutenticacionServicio
{
    void CerrarSesion(Guid sesionId);
}
