using System.Collections.Generic;
using System.Threading.Tasks;

namespace PosCafeteria.Dominio.Contratos;

// Adaptador WPF con sesión activa; reutiliza los DTO del contrato de ventas.
public sealed record BorradorLocalDto(BorradorDto Borrador, string? Documento, string? Telefono);
public interface IBorradoresLocalServicio
{
    Task<ResultadoOperacion<int>> GuardarAsync(int? id, int? clienteId, bool paraLlevar, IReadOnlyList<LineaCobroLocal> lineas, SesionUsuarioDto sesion);
    Task<ResultadoOperacion<IReadOnlyList<BorradorLocalDto>>> ListarAsync(SesionUsuarioDto sesion);
    Task<ResultadoOperacion> DescartarAsync(int id, SesionUsuarioDto sesion);
}
