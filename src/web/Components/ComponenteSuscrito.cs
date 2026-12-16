using Microsoft.AspNetCore.Components;
using SisRestaurant.Web.Services;

namespace SisRestaurant.Web.Components;

/// <summary>Base para componentes que se vuelven a dibujar cuando cambia el carrito o la mesa.</summary>
public abstract class ComponenteSuscrito : ComponentBase, IDisposable
{
    [Inject]
    protected CarritoState Carrito { get; set; } = default!;

    [Inject]
    protected MesaState Mesa { get; set; } = default!;

    protected virtual void OnCambio()
    {
    }

    protected override void OnInitialized()
    {
        Carrito.OnChange += Actualizar;
        Mesa.OnChange += Actualizar;
    }

    private void Actualizar()
    {
        OnCambio();
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        Carrito.OnChange -= Actualizar;
        Mesa.OnChange -= Actualizar;
        GC.SuppressFinalize(this);
    }
}
