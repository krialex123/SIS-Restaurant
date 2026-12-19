using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Interpreta respuestas HTTP de rechazo de sesión/mesa (401/403/410) diferenciando los 4 motivos
/// según el código devuelto por la API: sesión vencida, atención cerrada, QR revocado o mesa bloqueada/no habilitada.
/// </summary>
internal static class ErrorSesionApi
{
    private static readonly JsonSerializerOptions JsonOpciones = new(JsonSerializerDefaults.Web);

    private sealed record ErrorCodigo(string? Codigo);

    public static async Task<(EstadoSesionMesa Estado, string Mensaje)> InterpretarAsync(
        HttpResponseMessage respuesta,
        CancellationToken ct)
    {
        string? codigo = null;
        try
        {
            if (respuesta.Content is not null)
            {
                var body = await respuesta.Content.ReadFromJsonAsync<ErrorCodigo>(JsonOpciones, ct);
                codigo = body?.Codigo?.Trim().ToLowerInvariant();
            }
        }
        catch (JsonException)
        {
            // Cuerpo vacío o no JSON: se decide por código HTTP.
        }
        catch (NotSupportedException)
        {
        }

        var estado = Clasificar(respuesta.StatusCode, codigo);
        return (estado, MensajesQr.Sesion(estado));
    }

    public static EstadoSesionMesa Clasificar(HttpStatusCode status, string? codigo) => codigo switch
    {
        "qr_revocado" => EstadoSesionMesa.QrRevocado,
        "atencion_cerrada" or "sesion_cerrada" => EstadoSesionMesa.AtencionCerrada,
        "mesa_no_habilitada" or "mesa_bloqueada" => EstadoSesionMesa.MesaNoHabilitada,
        "sesion_vencida" or "sesion_expirada" => EstadoSesionMesa.Vencida,
        "qr_invalido" => EstadoSesionMesa.OtraMesa,
        _ => status switch
        {
            HttpStatusCode.Gone => EstadoSesionMesa.QrRevocado,
            HttpStatusCode.Forbidden => EstadoSesionMesa.MesaNoHabilitada,
            _ => EstadoSesionMesa.Vencida,
        },
    };

    public static EstadoQr ClasificarQr(HttpStatusCode status, string? codigo) => codigo switch
    {
        "qr_revocado" => EstadoQr.Revocado,
        "mesa_no_habilitada" or "mesa_bloqueada" => EstadoQr.MesaNoHabilitada,
        "sesion_vencida" or "sesion_expirada" => EstadoQr.Vencido,
        "qr_invalido" => EstadoQr.Invalido,
        _ => status switch
        {
            HttpStatusCode.Gone => EstadoQr.Revocado,
            HttpStatusCode.Forbidden => EstadoQr.MesaNoHabilitada,
            HttpStatusCode.BadRequest or HttpStatusCode.NotFound => EstadoQr.Invalido,
            _ => EstadoQr.SinConexion,
        },
    };
}
