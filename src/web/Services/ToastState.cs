namespace SisRestaurant.Web.Services;

public sealed class ToastState
{
    public string? Mensaje { get; private set; }

    /// <summary>True si el aviso es un rechazo (por ejemplo, cantidad máxima superada) y no una confirmación.</summary>
    public bool EsError { get; private set; }

    public int Version { get; private set; }

    public event Action? OnChange;

    public void Mostrar(string mensaje, bool esError = false)
    {
        Mensaje = mensaje;
        EsError = esError;
        Version++;
        OnChange?.Invoke();
        _ = OcultarAsync(Version, esError);
    }

    private async Task OcultarAsync(int version, bool esError)
    {
        await Task.Delay(esError ? 3200 : 1800);
        if (version == Version && Mensaje is not null)
        {
            Mensaje = null;
            OnChange?.Invoke();
        }
    }
}
