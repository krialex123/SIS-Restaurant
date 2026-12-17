
namespace SisRestaurant.Api.Endpoints;

public static class DemoEndpoints
{
    public static void MapDemoEndpoints(this WebApplication app, bool incluirPos = true)
    {
        var restauranteId = Guid.Parse(
            "550e8400-e29b-41d4-a716-446655440001");

        var salonId = Guid.Parse(
            "550e8400-e29b-41d4-a716-446655440002");

        var categoriaId = Guid.Parse(
            "550e8400-e29b-41d4-a716-446655440010");

        // Carta digital.
        app.MapGet("/api/v1/public/carta", () =>
            Results.Ok(new
            {
                version = 12,
                moneda = "PEN",
                restauranteDisponible = true,

                categorias = new[]
                {
                    new
                    {
                        id = categoriaId,
                        nombre = "Platos"
                    }
                },

                productos = new[]
                {
                    new
                    {
                        id = Guid.Parse(
                            "550e8400-e29b-41d4-a716-446655440011"),
                        categoriaId,
                        nombre = "Lomo saltado",
                        descripcion = "Lomo saltado con arroz",
                        imagenUrl = (string?)null,
                        precio = 25.00m,
                        disponible = true
                    },
                    new
                    {
                        id = Guid.Parse(
                            "550e8400-e29b-41d4-a716-446655440013"),
                        categoriaId,
                        nombre = "Arroz con pollo",
                        descripcion = "Arroz con pollo y ensalada",
                        imagenUrl = (string?)null,
                        precio = 18.00m,
                        disponible = true
                    },
                    new
                    {
                        id = Guid.Parse(
                            "550e8400-e29b-41d4-a716-446655440014"),
                        categoriaId,
                        nombre = "Ají de gallina",
                        descripcion = "Ají de gallina con arroz",
                        imagenUrl = (string?)null,
                        precio = 20.00m,
                        disponible = true
                    }
                }
            }))
            .WithName("ObtenerCartaDemo")
            .WithTags("Carta digital");

        if (!incluirPos) return;

        // Salones del restaurante.
        app.MapGet("/api/v1/pos/salones", () =>
            Results.Ok(new[]
            {
                new
                {
                    id = salonId,
                    restauranteId,
                    nombre = "Salón principal",
                    activo = true
                }
            }))
            .WithName("ObtenerSalonesDemo")
            .WithTags("Salones");

        // Mesas del restaurante.
        app.MapGet("/api/v1/pos/mesas", () =>
            Results.Ok(
                Enumerable.Range(1, 5).Select(numero => new
                {
                    id = Guid.Parse(
                        $"550e8400-e29b-41d4-a717-{numero:D12}"),
                    restauranteId,
                    salonId,
                    numero,
                    capacidad = 4,
                    activo = true
                })))
            .WithName("ObtenerMesasDemo")
            .WithTags("Mesas");
    }
}
