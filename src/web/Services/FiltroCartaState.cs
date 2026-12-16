namespace SisRestaurant.Web.Services;

/// <summary>Búsqueda y categoría de la carta. Se conservan al volver desde el detalle y se reinician al cambiar de mesa.</summary>
public sealed class FiltroCartaState
{
    public Guid? CategoriaId { get; set; }

    public string Texto { get; set; } = "";

    public void Reiniciar()
    {
        CategoriaId = null;
        Texto = "";
    }
}
