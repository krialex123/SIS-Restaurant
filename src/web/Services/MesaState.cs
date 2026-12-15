using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Contexto de mesa (ficticia en Fase 1) conservado entre pantallas y recargas de la sesión.</summary>
public sealed class MesaState(ISesionAlmacen almacen)
{
    public const string Clave = "sisweb.mesa";

    private bool _iniciado;

    public ContextoMesa? Contexto { get; private set; }

    public event Action? OnChange;

    public async Task InicializarAsync()
    {
        if (_iniciado)
        {
            return;
        }

        _iniciado = true;
        var json = await almacen.LeerAsync(Clave);
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                Contexto = JsonSerializer.Deserialize<ContextoMesa>(json);
            }
            catch (JsonException)
            {
                Contexto = null;
            }
        }

        OnChange?.Invoke();
    }

    public async Task EstablecerAsync(ContextoMesa contexto)
    {
        Contexto = contexto;
        await almacen.GuardarAsync(Clave, JsonSerializer.Serialize(contexto));
        OnChange?.Invoke();
    }

    public async Task LimpiarAsync()
    {
        Contexto = null;
        await almacen.EliminarAsync(Clave);
        OnChange?.Invoke();
    }
}
