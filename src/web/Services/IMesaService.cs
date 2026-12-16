using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Valida el token del QR de la mesa. Puerto: hoy solo existe el adaptador simulado.</summary>
public interface IMesaService
{
    /// <summary>Nunca lanza por un token malo: devuelve el estado (inválido, revocado, vencido o sin conexión).</summary>
    Task<ResultadoValidacionMesa> ValidarAsync(string? token, CancellationToken ct = default);
}
