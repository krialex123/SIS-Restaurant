using Microsoft.JSInterop;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Almacén de la sesión del navegador (sessionStorage). Solo datos DEMO.
/// <para>Revisión del PR #32: un fallo de lectura o escritura (modo privado, almacenamiento deshabilitado o cuota llena) ya
/// NO se ignora en silencio: las implementaciones lanzan <see cref="AlmacenSesionException"/> y cada llamador decide. El carrito
/// sigue funcionando en memoria; el envío de pedidos se bloquea si no puede conservar la clave de reintento
/// (ver <see cref="AlmacenSeguro"/> y <c>EnvioPedidoState</c>).</para>
/// </summary>
public interface ISesionAlmacen
{
    Task<string?> LeerAsync(string clave);

    Task GuardarAsync(string clave, string valor);

    Task EliminarAsync(string clave);
}

/// <summary>No se pudo leer o escribir en el almacenamiento del navegador.</summary>
public sealed class AlmacenSesionException(string mensaje, Exception? interna = null) : Exception(mensaje, interna);

/// <summary>Lecturas y escrituras que informan el fallo en lugar de lanzar.</summary>
public static class AlmacenSeguro
{
    public static async Task<(bool Ok, string? Valor)> IntentarLeerAsync(this ISesionAlmacen almacen, string clave)
    {
        try
        {
            return (true, await almacen.LeerAsync(clave));
        }
        catch (AlmacenSesionException)
        {
            return (false, null);
        }
    }

    public static async Task<bool> IntentarGuardarAsync(this ISesionAlmacen almacen, string clave, string valor)
    {
        try
        {
            await almacen.GuardarAsync(clave, valor);
            return true;
        }
        catch (AlmacenSesionException)
        {
            return false;
        }
    }

    public static async Task<bool> IntentarEliminarAsync(this ISesionAlmacen almacen, string clave)
    {
        try
        {
            await almacen.EliminarAsync(clave);
            return true;
        }
        catch (AlmacenSesionException)
        {
            return false;
        }
    }

    /// <summary>Guarda y vuelve a leer: solo es true si el valor quedó realmente persistido.</summary>
    public static async Task<bool> GuardarVerificadoAsync(this ISesionAlmacen almacen, string clave, string valor)
    {
        if (!await almacen.IntentarGuardarAsync(clave, valor))
        {
            return false;
        }

        var (ok, leido) = await almacen.IntentarLeerAsync(clave);
        return ok && leido == valor;
    }
}

public sealed class SesionAlmacenNavegador(IJSRuntime js) : ISesionAlmacen
{
    public async Task<string?> LeerAsync(string clave)
    {
        try
        {
            return await js.InvokeAsync<string?>("sessionStorage.getItem", clave);
        }
        catch (JSException ex)
        {
            throw new AlmacenSesionException("No se pudo leer el almacenamiento del navegador.", ex);
        }
    }

    public async Task GuardarAsync(string clave, string valor)
    {
        try
        {
            await js.InvokeVoidAsync("sessionStorage.setItem", clave, valor);
        }
        catch (JSException ex)
        {
            // Modo privado, almacenamiento bloqueado o cuota llena (QuotaExceededError).
            throw new AlmacenSesionException("No se pudo guardar en el almacenamiento del navegador.", ex);
        }
    }

    public async Task EliminarAsync(string clave)
    {
        try
        {
            await js.InvokeVoidAsync("sessionStorage.removeItem", clave);
        }
        catch (JSException ex)
        {
            throw new AlmacenSesionException("No se pudo eliminar del almacenamiento del navegador.", ex);
        }
    }
}

public sealed class SesionAlmacenMemoria : ISesionAlmacen
{
    private readonly Dictionary<string, string> _datos = [];

    /// <summary>Claves guardadas (para pruebas).</summary>
    public IReadOnlyCollection<string> Claves => _datos.Keys;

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

/// <summary>
/// Almacén persistente del navegador (<c>localStorage</c>). Sobrevive al cierre de la pestaña o del navegador.
/// Se usa únicamente para guardar referencias mínimas con vencimiento (identidad de comensal y referencia corta de envío
/// incierto) para recuperación tras cerrar el navegador, SIN almacenar datos sensibles ni detalles del carrito.
/// </summary>
public interface IAlmacenLocal : ISesionAlmacen;

public sealed class AlmacenLocalNavegador(IJSRuntime js) : IAlmacenLocal
{
    public async Task<string?> LeerAsync(string clave)
    {
        try
        {
            return await js.InvokeAsync<string?>("localStorage.getItem", clave);
        }
        catch (JSException ex)
        {
            throw new AlmacenSesionException("No se pudo leer el almacenamiento local del navegador.", ex);
        }
    }

    public async Task GuardarAsync(string clave, string valor)
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", clave, valor);
        }
        catch (JSException ex)
        {
            throw new AlmacenSesionException("No se pudo guardar en el almacenamiento local del navegador.", ex);
        }
    }

    public async Task EliminarAsync(string clave)
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.removeItem", clave);
        }
        catch (JSException ex)
        {
            throw new AlmacenSesionException("No se pudo eliminar del almacenamiento local del navegador.", ex);
        }
    }
}

public sealed class AlmacenLocalMemoria : IAlmacenLocal
{
    private readonly Dictionary<string, string> _datos = [];

    /// <summary>Claves guardadas (para pruebas).</summary>
    public IReadOnlyCollection<string> Claves => _datos.Keys;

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
