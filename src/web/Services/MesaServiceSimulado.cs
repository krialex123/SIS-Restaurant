using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Fase 1: tokens ficticios (demo-m01 … demo-m05). Fase 2: POST /api/v1/public/mesa/validar (MOD-03 #10).
/// </summary>
public sealed class MesaServiceSimulado : IMesaService
{
    public static readonly IReadOnlyList<string> TokensDemo = ["demo-m01", "demo-m02", "demo-m03", "demo-m04", "demo-m05"];

    public Task<ContextoMesa?> ValidarAsync(string? token, CancellationToken ct = default)
    {
        var limpio = token?.Trim().ToLowerInvariant();
        var indice = limpio is null ? -1 : TokensDemo.ToList().IndexOf(limpio);
        ContextoMesa? contexto = indice < 0
            ? null
            : new ContextoMesa(limpio!, indice + 1, "Salón principal", SesionActiva: true);
        return Task.FromResult(contexto);
    }
}
