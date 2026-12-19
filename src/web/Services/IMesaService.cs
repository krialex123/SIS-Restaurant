using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Valida el token del QR de la mesa y la sesión de atención. Puerto: hoy solo existe el adaptador simulado.</summary>
public interface IMesaService
{
    /// <summary>
    /// Valida el QR y une al celular a la atención vigente de la mesa (la abre si no hay ninguna).
    /// Nunca lanza por un token malo: devuelve el estado (inválido, revocado, vencido o sin conexión).
    /// </summary>
    /// <param name="token">Token del QR.</param>
    /// <param name="anterior">Sesión y comensal que el celular ya tenía. Si siguen siendo de la atención vigente se conserva el
    /// mismo comensal (volver a escanear no crea otra persona); si la atención cambió, se emite un comensal nuevo.</param>
    /// <param name="ct">Cancelación.</param>
    Task<ResultadoValidacionMesa> ValidarAsync(string? token, IdentidadComensal? anterior = null, CancellationToken ct = default);

    /// <summary>Comprueba que la sesión y el comensal enviados correspondan a la atención vigente de esa mesa.</summary>
    Task<EstadoSesionMesa> VerificarSesionAsync(ContextoMesa contexto, Guid sesionComensalId, CancellationToken ct = default);

    /// <summary>
    /// Invalida inmediatamente una sesión rechazada por el servidor (401/403/410) antes de su vencimiento local,
    /// para no reutilizar ese token ni esa identidad en futuras llamadas.
    /// </summary>
    void InvalidarSesion(ContextoMesa contexto) { }
}
