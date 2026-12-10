using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PosCafeteria.Dominio.Contratos;

// Extensión transitoria para el carrito WPF todavía en memoria.
// No sustituye IVentaServicio ni cambia el esquema de persistencia.
public sealed record LineaCobroLocal(int ProductoId, int Cantidad, decimal PrecioMostrado);
public sealed record CobroLocalRequest(Guid OperacionId, int TurnoId, int? ClienteId,
    bool ParaLlevar, IReadOnlyList<LineaCobroLocal> Lineas, decimal TotalMostrado, DatosCobroRequest Cobro, int? BorradorId = null);
public sealed record CobroRecuperadoDto(VentaConfirmadaDto Venta, string ClienteNombre,
    DateTime FechaEmisionUtc, string MetodoPago, decimal MontoRecibido, string Estado,
    IReadOnlyList<LineaBorradorDto> Lineas);

// Metadatos de recuperación, no almacenamiento de ventas ni credenciales.
public sealed record OperacionCobroPendiente(Guid OperacionId, int UsuarioId);

public interface IRegistroCobroPendiente
{
    OperacionCobroPendiente? Leer();
    void Guardar(OperacionCobroPendiente operacion);
    void Eliminar(OperacionCobroPendiente operacion);
}

public interface ICobroLocalServicio
{
    Task<ResultadoOperacion<CobroRecuperadoDto>> RecuperarCobroLocalAsync(Guid operacionId, SesionUsuarioDto sesion);
    Task<ResultadoOperacion<VentaConfirmadaDto>> ConfirmarCobroLocalAsync(CobroLocalRequest request, SesionUsuarioDto sesion);
}
