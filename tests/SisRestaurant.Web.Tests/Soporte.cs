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

    /// <summary>Servidor falso que entrega el carta-demo.json real copiado al directorio de salida.</summary>
    public static ManejadorFalso ServidorDemo() => new(peticion =>
    {
        var ruta = Path.Combine(AppContext.BaseDirectory, "demo", "carta-demo.json");
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(File.ReadAllText(ruta), System.Text.Encoding.UTF8, "application/json"),
        };
    });

    public static HttpClient Cliente(HttpMessageHandler manejador) => new(manejador) { BaseAddress = new Uri("http://localhost:5080/") };

    public static async Task<CartaDto> CartaDemoAsync()
        => await new Services.CatalogoServiceSimulado(Cliente(ServidorDemo())).ObtenerCartaAsync();
}
