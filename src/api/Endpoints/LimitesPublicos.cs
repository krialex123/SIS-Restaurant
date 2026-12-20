using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SisRestaurant.Api.Endpoints;

internal static class LimitesPublicos
{
    internal const string Carta = "Carta";
    internal const string Sesiones = "Sesiones";
    internal const string Envios = "Envios";
    internal const string Consultas = "Consultas";

    public static void AgregarLimitesPublicos(this WebApplicationBuilder builder)
    {
        builder.Services.AddRateLimiter(opciones =>
        {
            // Separar creación de sesiones, pedidos y lecturas para que el seguimiento
            // no consuma el cupo de confirmación de los dispositivos de la misma red.
            Agregar(Carta, 300);
            Agregar(Sesiones, 60);
            Agregar(Envios, 120);
            Agregar(Consultas, 600);

            void Agregar(string nombre, int predeterminado)
            {
                var limite = builder.Configuration.GetValue($"LimitesPublicos:{nombre}", predeterminado);
                if (limite < 1)
                    throw new InvalidOperationException($"LimitesPublicos:{nombre} debe ser positivo.");
                opciones.AddPolicy(nombre, http =>
                {
                    var ip = http.Connection.RemoteIpAddress;
                    var clave = ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4().ToString() : ip?.ToString();
                    return RateLimitPartition.GetFixedWindowLimiter(clave ?? "sin-direccion", _ =>
                        new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = limite,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0,
                            AutoReplenishment = true
                        });
                });
            }

            opciones.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            opciones.OnRejected = async (contexto, ct) =>
            {
                var respuesta = contexto.HttpContext.Response;
                var segundos = contexto.Lease.TryGetMetadata(MetadataName.RetryAfter, out var espera)
                    ? Math.Max(1, (int)Math.Ceiling(espera.TotalSeconds)) : 60;
                respuesta.Headers.RetryAfter = segundos.ToString(CultureInfo.InvariantCulture);
                respuesta.Headers.CacheControl = "no-store";
                await respuesta.WriteAsJsonAsync(new { codigo = "demasiadas_solicitudes", reintentarEnSegundos = segundos }, ct);
            };
        });
    }
}
