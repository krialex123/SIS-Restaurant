using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

public interface IMesaService
{
    /// <summary>Devuelve el contexto de la mesa o null si el token no es válido.</summary>
    Task<ContextoMesa?> ValidarAsync(string? token, CancellationToken ct = default);
}
