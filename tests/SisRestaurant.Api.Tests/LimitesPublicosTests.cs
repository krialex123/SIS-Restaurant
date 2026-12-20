using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SisRestaurant.Api.Tests;

public class LimitesPublicosTests
{
    [Fact]
    public async Task SesionLimitada_NoBloqueaCartaCajaNiPreflight()
    {
        using var servidor = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Central", "Server=localhost;Database=sin_conexion");
            builder.UseSetting("Pedidos:Habilitados", "true");
            builder.UseSetting("Pos:Habilitado", "true");
            builder.UseSetting("LimitesPublicos:Sesiones", "1");
            builder.UseSetting("LimitesPublicos:Envios", "1");
        });
        using var cliente = servidor.CreateClient();
        const string sesion = "/api/v1/public/mesa/sesion";
        const string pedidos = "/api/v1/public/pedidos";
        const string origen = "http://localhost:5080";
        cliente.DefaultRequestHeaders.Add("Origin", origen);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, sesion);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        using var opciones = await cliente.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.NoContent, opciones.StatusCode);

        // Los cuerpos inválidos permiten probar el límite antes de acceder a MySQL.
        var qr = new { token = "corto" };
        using var primera = await cliente.PostAsJsonAsync(sesion, qr);
        Assert.Equal(HttpStatusCode.BadRequest, primera.StatusCode);
        cliente.DefaultRequestHeaders.Add("X-Forwarded-For", "192.0.2.55");
        using var exceso = await cliente.PostAsJsonAsync(sesion, qr);
        Assert.Equal(HttpStatusCode.TooManyRequests, exceso.StatusCode);
        Assert.True(exceso.Headers.CacheControl?.NoStore);
        Assert.True(exceso.Headers.RetryAfter?.Delta?.TotalSeconds is >= 1 and <= 60);
        Assert.Contains(origen, exceso.Headers.GetValues("Access-Control-Allow-Origin"));
        Assert.Contains("demasiadas_solicitudes", await exceso.Content.ReadAsStringAsync());

        using var carta = await cliente.PostAsJsonAsync("/api/v1/public/carta/mesa", qr);
        Assert.Equal(HttpStatusCode.BadRequest, carta.StatusCode);
        using var envio = await cliente.PostAsJsonAsync(pedidos, new { lineas = System.Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, envio.StatusCode);
        using var repetido = await cliente.PostAsJsonAsync(pedidos, qr);
        Assert.Equal(HttpStatusCode.TooManyRequests, repetido.StatusCode);
        using var caja = await cliente.GetAsync("/api/v1/pos/mesas");
        Assert.Equal(HttpStatusCode.Unauthorized, caja.StatusCode);
        using var salud = await cliente.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, salud.StatusCode);
    }
}
