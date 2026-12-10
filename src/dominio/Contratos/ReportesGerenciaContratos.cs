using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PosCafeteria.Dominio.Contratos;

// Proyección de lectura para las pantallas de detalle pendientes del PBI-04.
public sealed record LineaReporteGerenciaDto(int ProductoId, string Nombre, int Cantidad, decimal PrecioUnitario);
public sealed record VentaReporteGerenciaDto(int VentaId, DateTime FechaPeru, string Comprobante, string Cliente,
    string MetodoPago, decimal Bruto, decimal DescuentoPorcentaje, decimal Consumo, decimal Propina,
    IReadOnlyList<LineaReporteGerenciaDto> Lineas);
public sealed record CierreReporteGerenciaDto(int TurnoId, string Usuario, DateTime FechaPeru, decimal Fondo,
    decimal VentasConfirmadasActuales, decimal PropinasActuales, decimal Ingresos, decimal Egresos,
    decimal Esperado, decimal Contado, decimal Diferencia);
public sealed record HistorialGerenciaDto(IReadOnlyList<VentaReporteGerenciaDto> Ventas,
    IReadOnlyList<CierreReporteGerenciaDto> Cierres);
public interface IHistorialGerenciaServicio
{
    Task<ResultadoOperacion<HistorialGerenciaDto>> ConsultarAsync(SesionUsuarioDto sesion);
}
