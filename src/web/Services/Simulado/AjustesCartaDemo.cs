using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// SIMULADO: cambios de precio o disponibilidad hechos «por el local» durante la demo (caso demo-cambia-precio).
/// <see cref="CatalogoServiceSimulado"/> y <see cref="PedidoServiceSimulado"/> leen la misma carta ajustada, como harían
/// la API y la base de datos reales. Se guarda en sessionStorage para que una recarga no deshaga el cambio.
/// Cada lote de ajustes sube la versión de la carta en 1.
/// </summary>
public sealed class AjustesCartaDemo(ISesionAlmacen almacen)
{
    public const string Clave = "sisweb.demo.ajustes-carta";

    private sealed record Ajuste(Guid SucursalId, Guid ProductoId, decimal? Precio, bool? Disponible, int Lote);

    private List<Ajuste> _ajustes = [];
    private bool _cargado;

    public async Task<CartaDto> AplicarAsync(Guid sucursalId, CartaDto carta)
    {
        await CargarAsync();
        var propios = _ajustes.Where(a => a.SucursalId == sucursalId).ToList();
        if (propios.Count == 0)
        {
            return carta;
        }

        var productos = carta.Productos.Select(p =>
        {
            foreach (var a in propios.Where(a => a.ProductoId == p.Id))
            {
                p = p with { Precio = a.Precio ?? p.Precio, Disponible = a.Disponible ?? p.Disponible };
            }

            return p;
        }).ToList();
        return carta with { Version = carta.Version + propios.Select(a => a.Lote).Distinct().Count(), Productos = productos };
    }

    /// <summary>Registra un lote de cambios (sube la versión de la carta de esa sede en 1).</summary>
    public async Task RegistrarAsync(Guid sucursalId, IEnumerable<(Guid ProductoId, decimal? Precio, bool? Disponible)> cambios)
    {
        await CargarAsync();
        var lote = _ajustes.Count == 0 ? 1 : _ajustes.Max(a => a.Lote) + 1;
        _ajustes.AddRange(cambios.Select(c => new Ajuste(sucursalId, c.ProductoId, c.Precio, c.Disponible, lote)));
        await almacen.IntentarGuardarAsync(Clave, JsonSerializer.Serialize(_ajustes));
    }

    private async Task CargarAsync()
    {
        if (_cargado)
        {
            return;
        }

        _cargado = true;
        try
        {
            var (_, json) = await almacen.IntentarLeerAsync(Clave);
            _ajustes = string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<Ajuste>>(json) ?? [];
        }
        catch (JsonException)
        {
            _ajustes = [];
        }
    }
}
