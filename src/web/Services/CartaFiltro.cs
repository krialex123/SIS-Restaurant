using System.Text;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Reglas de visibilidad y búsqueda de la carta (sin estado, se prueban sin navegador).</summary>
public static class CartaFiltro
{
    /// <summary>Productos visibles: solo publicados, de la categoría elegida y cuyo nombre contiene el texto.</summary>
    public static IReadOnlyList<ProductoDto> Aplicar(CartaDto carta, string? texto, Guid? categoriaId)
    {
        var buscado = Normalizar(texto);
        return carta.Productos
            .Where(p => p.Publicado)
            .Where(p => categoriaId is null || p.CategoriaId == categoriaId)
            .Where(p => buscado.Length == 0 || Normalizar(p.Nombre).Contains(buscado, StringComparison.Ordinal))
            .ToList();
    }

    /// <summary>Categorías con al menos un producto publicado, en el orden de la API.</summary>
    public static IReadOnlyList<CategoriaDto> Categorias(CartaDto carta)
        => carta.Categorias.Where(c => carta.Productos.Any(p => p.Publicado && p.CategoriaId == c.Id)).ToList();

    /// <summary>Minúsculas, sin tildes ni espacios repetidos. Tabla propia: no depende de ICU en WebAssembly.</summary>
    public static string Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            return "";
        }

        var sb = new StringBuilder(texto.Length);
        var espacio = false;
        foreach (var c in texto.Trim().ToLowerInvariant())
        {
            if (char.IsWhiteSpace(c))
            {
                espacio = true;
                continue;
            }

            if (espacio)
            {
                sb.Append(' ');
                espacio = false;
            }

            sb.Append(c switch
            {
                'á' or 'à' or 'ä' or 'â' => 'a',
                'é' or 'è' or 'ë' or 'ê' => 'e',
                'í' or 'ì' or 'ï' or 'î' => 'i',
                'ó' or 'ò' or 'ö' or 'ô' => 'o',
                'ú' or 'ù' or 'ü' or 'û' => 'u',
                'ñ' => 'n',
                _ => c,
            });
        }

        return sb.ToString();
    }
}
