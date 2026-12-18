using Microsoft.AspNetCore.Components;
using SisRestaurant.Web.Services;

namespace SisRestaurant.Web.Components;

/// <summary>Base para componentes que se vuelven a dibujar cuando cambia el carrito, la mesa, la revalidación de la carta o el envío del pedido.</summary>
public abstract class ComponenteSuscrito : ComponentBase, IDisposable
{
    [Inject]
    protected CarritoState Carrito { get; set; } = default!;

    [Inject]
    protected MesaState Mesa { get; set; } = default!;

    [Inject]
    protected RevalidacionCartaState Revalidacion { get; set; } = default!;

    [Inject]
    protected EnvioPedidoState Envio { get; set; } = default!;

    protected virtual void OnCambio()
    {
    }

    protected override void OnInitialized()
    {
        Carrito.OnChange += Actualizar;
        Mesa.OnChange += Actualizar;
        Revalidacion.OnChange += Actualizar;
        Envio.OnChange += Actualizar;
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
        Revalidacion.OnChange -= Actualizar;
        Envio.OnChange -= Actualizar;
        GC.SuppressFinalize(this);
    }
}
