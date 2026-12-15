namespace SisRestaurant.Web.Services;

public sealed class ToastState
{
    public string? Mensaje { get; private set; }

    public int Version { get; private set; }

    public event Action? OnChange;

    public void Mostrar(string mensaje)
    {
        Mensaje = mensaje;
        Version++;
        OnChange?.Invoke();
        _ = OcultarAsync(Version);
    }

    private async Task OcultarAsync(int version)
    {
        await Task.Delay(1800);
        if (version == Version && Mensaje is not null)
        {
            Mensaje = null;
            OnChange?.Invoke();
        }
    }
}
