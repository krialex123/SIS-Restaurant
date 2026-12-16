using System.Text.Json.Serialization;

namespace SisRestaurant.Web.Models;

/// <summary>
/// Contexto autorizado de la mesa tras leer el QR: sede (sucursal), salón, mesa y vigencia de la sesión.
/// SUPUESTO: forma propuesta para la respuesta de POST /api/v1/public/mesa/validar. Ese contrato NO existe
/// todavía en la API y está pendiente de acordar con Alexander; hoy se genera en <c>MesaServiceSimulado</c>.
/// <para><c>SesionMesaId</c> (entrega 2, PROPUESTA): identifica la atención abierta en la mesa. Es opcional para que un
/// contexto guardado por la entrega 1 siga leyéndose; sin él no se puede enviar un pedido y se pide volver a escanear.</para>
/// </summary>
public sealed record ContextoMesa(
    string Token,
    Guid SucursalId,
    string Sede,
    Guid MesaId,
    string Salon,
    int Numero,
    DateTimeOffset VenceUtc,
    Guid? SesionMesaId = null)
{
    /// <summary>Identifica la mesa sin ambigüedad: dos sedes pueden tener una «mesa 5».</summary>
    [JsonIgnore]
    public string Clave => $"{SucursalId:N}:{MesaId:N}";

    /// <summary>Falso para datos incompletos (por ejemplo, un contexto guardado por la Fase 1).</summary>
    [JsonIgnore]
    public bool EsCompleto => SucursalId != Guid.Empty && MesaId != Guid.Empty && Numero > 0
                              && !string.IsNullOrWhiteSpace(Sede) && !string.IsNullOrWhiteSpace(Salon);

    public bool Vigente(DateTimeOffset ahora) => ahora < VenceUtc;
}

/// <summary>Resultado de validar el token del QR.</summary>
public enum EstadoQr
{
    Valido,
    Invalido,
    Revocado,
    Vencido,
    SinConexion,
}

public sealed record ResultadoValidacionMesa(EstadoQr Estado, ContextoMesa? Contexto)
{
    public static ResultadoValidacionMesa Valido(ContextoMesa contexto) => new(EstadoQr.Valido, contexto);

    public static ResultadoValidacionMesa Error(EstadoQr estado) => estado == EstadoQr.Valido
        ? throw new ArgumentException("Un resultado válido necesita contexto.", nameof(estado))
        : new(estado, null);
}
