using Microsoft.JSInterop;

namespace SisRestaurant.Web.Services;

/// <summary>Almacén de la sesión del navegador (sessionStorage). Solo datos DEMO.</summary>
public interface ISesionAlmacen
{
    Task<string?> LeerAsync(string clave);

    Task GuardarAsync(string clave, string valor);

    Task EliminarAsync(string clave);
}

public sealed class SesionAlmacenNavegador(IJSRuntime js) : ISesionAlmacen
{
    public async Task<string?> LeerAsync(string clave)
    {
        try
        {
            return await js.InvokeAsync<string?>("sessionStorage.getItem", clave);
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async Task GuardarAsync(string clave, string valor)
    {
        try
        {
            await js.InvokeVoidAsync("sessionStorage.setItem", clave, valor);
        }
        catch (JSException)
        {
            // Modo privado o almacenamiento bloqueado: la app sigue funcionando sin persistencia.
        }
    }

    public async Task EliminarAsync(string clave)
    {
        try
        {
            await js.InvokeVoidAsync("sessionStorage.removeItem", clave);
        }
        catch (JSException)
        {
        }
    }
}

public sealed class SesionAlmacenMemoria : ISesionAlmacen
{
    private readonly Dictionary<string, string> _datos = [];

    public Task<string?> LeerAsync(string clave) =>
        Task.FromResult(_datos.TryGetValue(clave, out var valor) ? valor : null);

    public Task GuardarAsync(string clave, string valor)
    {
        _datos[clave] = valor;
        return Task.CompletedTask;
    }

    public Task EliminarAsync(string clave)
    {
        _datos.Remove(clave);
        return Task.CompletedTask;
    }
}
