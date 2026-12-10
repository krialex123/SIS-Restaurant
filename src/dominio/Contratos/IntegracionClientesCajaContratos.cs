using System;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace PosCafeteria.Dominio.Contratos;

public interface IConsultaClienteServicio : IClienteServicio
{
    Task<ResultadoOperacion<ClienteDto>> BuscarDniAsync(string dni);
}

public sealed record TurnoAbiertoDto(int Id, int UsuarioId, decimal MontoInicial, DateTime FechaAperturaUtc);

public sealed record MovimientoCajaVistaDto(int Id, DateTime FechaUtc, string Tipo, string Origen, string Concepto, decimal Monto);
public sealed record ArqueoCajaDto(int TurnoId, int UsuarioId, DateTime FechaAperturaUtc, DateTime? FechaCierreUtc,
    decimal FondoInicial, decimal Ingresos, decimal Egresos, decimal Esperado, decimal? Contado, decimal? Diferencia,
    decimal VentasEfectivo, decimal YapePlin, decimal Tarjeta, int CantidadPagos, bool PuedeOperar,
    IReadOnlyList<MovimientoCajaVistaDto> Movimientos);

// Adaptación con sesión del flujo de caja; la anulación permanece pendiente.
public interface IAperturaCajaServicio
{
    Task<ResultadoOperacion<TurnoAbiertoDto?>> ConsultarTurnoAsync(SesionUsuarioDto sesion);
    Task<ResultadoOperacion<ArqueoCajaDto?>> ConsultarArqueoAsync(SesionUsuarioDto sesion);
    Task<ResultadoOperacion> RegistrarMovimientoCajaAsync(RegistrarMovimientoCajaRequest request, SesionUsuarioDto sesion);
    Task<ResultadoOperacion<ResumenCierreDto>> CerrarTurnoAsync(CerrarTurnoRequest request, ArqueoCajaDto vista, SesionUsuarioDto sesion);
    Task<ResultadoOperacion<int>> AbrirTurnoAsync(AbrirTurnoRequest request, SesionUsuarioDto sesion);
}
