using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PosCafeteria.Dominio.Contratos;

public sealed record VentaAnulacionVista(int VentaId, int TurnoId, DateTime FechaPeru, string Comprobante,
    string Cliente, string Metodo, decimal Total, string Estado, bool Anulable, string? Motivo);

public interface IAnulacionLocalServicio
{
    Task<ResultadoOperacion<IReadOnlyList<VentaAnulacionVista>>> ConsultarAsync(SesionUsuarioDto sesion);
    Task<ResultadoOperacion> AnularAsync(AnularVentaRequest request, SesionUsuarioDto sesion, string? referenciaExterna);
}
