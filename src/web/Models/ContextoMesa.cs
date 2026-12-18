using System.Text.Json.Serialization;

namespace SisRestaurant.Web.Models;

/// <summary>
/// Contexto autorizado de la mesa tras leer el QR. Separa dos cosas (revisión del PR #32):
/// <list type="bullet">
/// <item><b>Identidad permanente de la mesa</b>: <see cref="SucursalId"/> + <see cref="SalonId"/> + <see cref="MesaId"/>
/// (<see cref="ClaveMesa"/>). Dos sedes o dos salones pueden tener una «mesa 5»: el número solo se muestra.</item>
/// <item><b>Sesión temporal de atención</b>: <see cref="SesionMesaId"/> (la comparten todos los comensales de la misma atención)
/// y <see cref="SesionComensalId"/> (identifica a cada celular dentro de esa atención).</item>
/// </list>
/// Contexto de mesa usado en la web. En main (PR #34 y #35) ya existen POST /api/v1/public/mesa/validar y POST /api/v1/public/mesa/sesion
/// (ver src/web/docs/CONTRATOS-PR32.md); en esta rama se genera en <c>MesaServiceSimulado</c>. Los campos de sesión son opcionales
/// para que un contexto guardado por una entrega anterior siga leyéndose (sin sesión no se puede enviar y se pide volver a escanear).
/// </summary>
public sealed record ContextoMesa(
    string Token,
    Guid SucursalId,
    string Sede,
    Guid MesaId,
    string Salon,
    int Numero,
    DateTimeOffset VenceUtc,
    Guid? SesionMesaId = null,
    Guid SalonId = default,
    Guid? SesionComensalId = null)
{
    /// <summary>Identidad permanente de la mesa: sede + salón + mesa. No cambia entre atenciones.</summary>
    [JsonIgnore]
    public string ClaveMesa => $"{SucursalId:N}:{SalonId:N}:{MesaId:N}";

    /// <summary>
    /// Clave de la atención: mesa + <see cref="SesionMesaId"/>. Una nueva atención en la misma mesa tiene otra clave, por eso no
    /// hereda el carrito, los pedidos ni los envíos pendientes de la anterior.
    /// </summary>
    [JsonIgnore]
    public string Clave => $"{ClaveMesa}:{(SesionMesaId is { } sesion ? sesion.ToString("N") : "sin-sesion")}";

    /// <summary>Clave del comensal dentro de la atención: aísla envíos pendientes y pedidos propios de cada celular.</summary>
    [JsonIgnore]
    public string ClaveComensal => $"{Clave}:{(SesionComensalId is { } comensal ? comensal.ToString("N") : "sin-comensal")}";

    /// <summary>Sesión de mesa y comensal, si las dos existen.</summary>
    [JsonIgnore]
    public IdentidadComensal? Identidad => SesionMesaId is { } mesa && SesionComensalId is { } comensal
        ? new IdentidadComensal(mesa, comensal)
        : null;

    /// <summary>Tiene sesión de atención y comensal (requisito para enviar o consultar pedidos).</summary>
    [JsonIgnore]
    public bool TieneSesion => SesionMesaId is { } mesa && mesa != Guid.Empty
                               && SesionComensalId is { } comensal && comensal != Guid.Empty;

    /// <summary>Falso para datos incompletos (por ejemplo, un contexto guardado por la Fase 1).</summary>
    [JsonIgnore]
    public bool EsCompleto => SucursalId != Guid.Empty && MesaId != Guid.Empty && Numero > 0
                              && !string.IsNullOrWhiteSpace(Sede) && !string.IsNullOrWhiteSpace(Salon);

    public bool Vigente(DateTimeOffset ahora) => ahora < VenceUtc;

    /// <summary>Código corto para mostrar (no es secreto ni sirve para autorizar).</summary>
    /// <summary>Código corto (4 hex) para mostrar una sesión o comensal sin exponer el identificador completo. Mezcla los 16 bytes para que identificadores parecidos no compartan código.</summary>
    public static string Corto(Guid? id)
    {
        if (id is not { } valor || valor == Guid.Empty)
        {
            return "----";
        }

        var hash = 0;
        foreach (var b in valor.ToByteArray())
        {
            hash = ((hash * 31) + b) & 0xFFFF;
        }

        return hash.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>Sesión de mesa + comensal que el celular ya tenía. Se envía al volver a escanear para conservar su identidad.</summary>
public sealed record IdentidadComensal(Guid SesionMesaId, Guid SesionComensalId);

/// <summary>Resultado de validar el token del QR.</summary>
public enum EstadoQr
{
    Valido,
    Invalido,
    Revocado,
    Vencido,
    SinConexion,
}

/// <summary>
/// Validación de la sesión enviada contra la sesión vigente de la mesa (la hace el servidor antes de registrar un pedido).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<EstadoSesionMesa>))]
public enum EstadoSesionMesa
{
    Vigente,

    /// <summary>La sesión del celular venció.</summary>
    Vencida,

    /// <summary>El QR de la mesa fue revocado o reemplazado.</summary>
    QrRevocado,

    /// <summary>El POS cerró esa atención: hay que escanear de nuevo para abrir o unirse a la atención actual.</summary>
    AtencionCerrada,

    /// <summary>La sesión no corresponde a esa mesa (otra sede, salón o mesa).</summary>
    OtraMesa,

    /// <summary>El comensal no pertenece a la atención.</summary>
    ComensalNoRegistrado,

    /// <summary>Contexto sin sesión de mesa o sin comensal (por ejemplo, guardado por la entrega 1).</summary>
    SinSesion,
}

public sealed record ResultadoValidacionMesa(EstadoQr Estado, ContextoMesa? Contexto)
{
    public static ResultadoValidacionMesa Valido(ContextoMesa contexto) => new(EstadoQr.Valido, contexto);

    public static ResultadoValidacionMesa Error(EstadoQr estado) => estado == EstadoQr.Valido
        ? throw new ArgumentException("Un resultado válido necesita contexto.", nameof(estado))
        : new(estado, null);
}
