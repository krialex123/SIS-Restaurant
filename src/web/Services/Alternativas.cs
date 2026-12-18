using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Sugiere platos disponibles de la misma categoría cuando uno se agota o se retira del carrito (mejora propuesta en la revisión
/// del PR #32). Primero los de precio más parecido.
/// </summary>
public static class Alternativas
{
    public const int MaximoPorDefecto = 3;

    public static IReadOnlyList<ProductoDto> Sugerir(CartaDto? carta, ProductoDto producto, int maximo = MaximoPorDefecto,
        IEnumerable<Guid>? excluir = null)
    {
        if (carta is null || maximo <= 0)
        {
            return [];
        }

        var excluidos = excluir?.ToHashSet() ?? [];
        return carta.Productos
            .Where(p => p.Publicado && p.Disponible && p.Id != producto.Id && p.CategoriaId == producto.CategoriaId && !excluidos.Contains(p.Id))
            .OrderBy(p => Math.Abs(p.Precio - producto.Precio))
            .ThenBy(p => p.Nombre, StringComparer.CurrentCulture)
            .Take(maximo)
            .ToList();
    }
}
