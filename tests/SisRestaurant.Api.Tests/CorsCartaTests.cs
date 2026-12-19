using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SisRestaurant.Api.Tests;

public class CorsCartaTests
{
    [Theory]
    [InlineData("Development", "/api/v1/public/pedidos", "http://localhost:5080", "GET", true)]
    [InlineData("Development", "/api/v1/public/mesa/sesion", "http://localhost:5080", "POST", true)]
    [InlineData("Development", "/api/v1/public/pedidos", "https://otro.example", "GET", false)]
    [InlineData("Production", "/api/v1/public/pedidos", "http://localhost:5080", "GET", false)]
    [InlineData("Development", "/api/v1/pos/mesas", "http://localhost:5080", "GET", false)]
    [InlineData("Production", "/api/v1/public/pedidos", "https://carta.example", "POST", true)]
    public async Task PreflightRestringido(string entorno, string ruta, string origen, string metodo, bool permitido)
    {
        using var servidor = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(entorno);
            if (origen == "https://carta.example")
                builder.UseSetting("Web:Origenes:0", origen);
        });
        using var cliente = servidor.CreateClient();
        using var solicitud = new HttpRequestMessage(HttpMethod.Options, ruta);
        solicitud.Headers.Add("Origin", origen);
        solicitud.Headers.Add("Access-Control-Request-Method", metodo);
        solicitud.Headers.Add("Access-Control-Request-Headers", "authorization,content-type,idempotency-key");
        using var respuesta = await cliente.SendAsync(solicitud);
        Assert.Equal(permitido, respuesta.Headers.Contains("Access-Control-Allow-Origin"));
        if (!permitido) return;
        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);
        Assert.Equal(origen, Assert.Single(respuesta.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains(metodo, string.Join(",", respuesta.Headers.GetValues("Access-Control-Allow-Methods")));
        var cabeceras = string.Join(",", respuesta.Headers.GetValues("Access-Control-Allow-Headers")).ToLowerInvariant();
        Assert.Contains("authorization", cabeceras);
        Assert.Contains("idempotency-key", cabeceras);
        Assert.Contains("content-type", cabeceras);
    }
}
