using System.Net;
using System.Net.Http.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Tests;

internal sealed class ManejadorFalso(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    public List<HttpRequestMessage> Peticiones { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Peticiones.Add(request);
        return Task.FromResult(responder(request));
    }
}

internal static class Soporte
{
    public static readonly Guid CategoriaId = Guid.Parse("c0000000-0000-4000-8000-000000000001");

    public static ProductoDto Producto(decimal precio = 16.50m, bool disponible = true, string nombre = "Causa limeña")
        => new(Guid.NewGuid(), CategoriaId, nombre, "Descripción", null, precio, disponible);

    /// <summary>Servidor falso que entrega los JSON demo reales (wwwroot/demo) copiados al directorio de salida.</summary>
    public static ManejadorFalso ServidorDemo() => new(peticion =>
    {
        var archivo = Path.GetFileName(peticion.RequestUri!.AbsolutePath);
        var ruta = Path.Combine(AppContext.BaseDirectory, "demo", archivo);
        return File.Exists(ruta)
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(File.ReadAllText(ruta), System.Text.Encoding.UTF8, "application/json"),
            }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    });

    public static HttpClient Cliente(HttpMessageHandler manejador) => new(manejador) { BaseAddress = new Uri("http://localhost:5080/") };

    /// <summary>Carta demo de una sede (por defecto, Centro).</summary>
    public static async Task<CartaDto> CartaDemoAsync(Services.SedeDemo? sede = null)
        => await new Services.CatalogoServiceSimulado(Cliente(ServidorDemo())).ObtenerCartaAsync((sede ?? Services.SedesDemo.Centro).Id);

    public static readonly Guid SedeCentro = Services.SedesDemo.Centro.Id;
}

/// <summary>Reloj controlable para probar el vencimiento de la sesión sin esperar.</summary>
internal sealed class RelojFalso(DateTimeOffset inicio) : TimeProvider
{
    private DateTimeOffset _ahora = inicio;

    public override DateTimeOffset GetUtcNow() => _ahora;

    public void Avanzar(TimeSpan tiempo) => _ahora += tiempo;
}
