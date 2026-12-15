namespace SisRestaurant.Web.Models;

/// <summary>
/// SUPUESTO: respuesta de POST /api/v1/public/mesa/validar (contrato en borrador, MOD-03 #10).
/// En la Fase 1 se genera de forma simulada a partir de un token ficticio.
/// </summary>
public sealed record ContextoMesa(string Token, int Numero, string Salon, bool SesionActiva);
