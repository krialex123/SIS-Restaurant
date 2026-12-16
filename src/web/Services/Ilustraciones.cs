using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Ilustración provisional (emoji) mientras el contrato no traiga imagenUrl. Es solo presentación:
/// no forma parte del contrato ni se envía al backend.
/// </summary>
public static class Ilustraciones
{
    private static readonly (string Pista, string Emoji)[] PorNombre =
    [
        ("huanca", "🥔"), ("causa", "🥑"), ("tequeño", "🥟"), ("anticucho", "🍢"),
        ("ceviche", "🐟"), ("lomo", "🥩"), ("ají de gallina", "🍛"), ("arroz", "🍚"),
        ("chicha", "🥤"), ("limonada", "🍋"), ("suspiro", "🍮"), ("picarones", "🍩"),
        ("pollo", "🍗"), ("sopa", "🍲"), ("ensalada", "🥗"), ("cerveza", "🍺"), ("café", "☕"),
    ];

    public static string Emoji(ProductoDto producto)
    {
        var nombre = producto.Nombre.ToLowerInvariant();
        foreach (var (pista, emoji) in PorNombre)
        {
            if (nombre.Contains(pista, StringComparison.Ordinal))
            {
                return emoji;
            }
        }

        return "🍽️";
    }
}
