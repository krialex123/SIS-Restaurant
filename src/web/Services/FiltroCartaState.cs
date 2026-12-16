namespace SisRestaurant.Web.Services;

/// <summary>Categoría seleccionada en la carta (null = todas). Se conserva al volver desde el detalle.</summary>
public sealed class FiltroCartaState
{
    public Guid? CategoriaId { get; set; }
}
