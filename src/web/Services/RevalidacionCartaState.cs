using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Resultado de la última consulta de la carta de la sede.</summary>
public enum EstadoCarta
{
    /// <summary>Todavía no se consultó la carta en esta sesión de la app.</summary>
    SinConsultar,

    /// <summary>Consulta en curso.</summary>
    Consultando,

    /// <summary>La carta se leyó y el carrito se revalidó con ella.</summary>
    Vigente,

    /// <summary>No se pudo leer la carta (sin conexión, error del servidor o respuesta inválida).</summary>
    SinConexion,

    /// <summary>El QR fue revocado o la sesión ya no es válida: detener consultas y ofrecer reescanear.</summary>
    SesionInvalida,
}

/// <summary>
/// Carta vigente de la sede de la mesa, compartida por la carta, el detalle, el panel lateral y la página del carrito.
/// Cada consulta exitosa revalida el carrito (precio, disponibilidad y publicación). Si la consulta falla, el carrito
/// se conserva tal cual y la confirmación queda bloqueada hasta que un reintento salga bien.
/// </summary>
public sealed class RevalidacionCartaState(ICatalogoService catalogo, CarritoState carrito)
{
    private int _intento;

    public EstadoCarta Estado { get; private set; } = EstadoCarta.SinConsultar;

    /// <summary>Última carta leída de <see cref="SucursalId"/>. Se conserva si un reintento posterior falla.</summary>
    public CartaDto? Carta { get; private set; }

    /// <summary>Sede de la última consulta.</summary>
    public Guid? SucursalId { get; private set; }

    /// <summary>Mensaje cuando el QR fue revocado o inválido al consultar la carta.</summary>
    public string? MensajeSesion { get; private set; }

    public event Action? OnChange;

    /// <summary>La carta de esa sede se revalidó con éxito en la última consulta.</summary>
    public bool VigentePara(Guid sucursalId) => Estado == EstadoCarta.Vigente && SucursalId == sucursalId && Carta is not null;

    /// <summary>Carta disponible para mostrar (puede ser la última buena aunque el reintento haya fallado).</summary>
    public CartaDto? CartaDe(Guid sucursalId) => SucursalId == sucursalId ? Carta : null;

    /// <summary>
    /// Consulta la carta de la sede y, si sale bien, sincroniza el carrito. Devuelve true si quedó vigente.
    /// Si llega una respuesta de una consulta anterior (por ejemplo, tras cambiar de sede) se ignora.
    /// </summary>
    public Task<bool> RevalidarAsync(Guid sucursalId, CancellationToken ct = default)
        => RevalidarAsync(sucursalId, sinCache: false, ct);

    /// <summary>Igual que <see cref="RevalidarAsync(Guid, CancellationToken)"/>, pero sin caché: se usa antes de enviar.</summary>
    public Task<bool> RevalidarAntesDeEnviarAsync(Guid sucursalId, CancellationToken ct = default)
        => RevalidarAsync(sucursalId, sinCache: true, ct);

    /// <summary>
    /// Revalidación silenciosa para la actualización automática de disponibilidad (revisión del PR #32): no pasa por
    /// «Consultando», no borra la carta mostrada y, si falla, no cambia nada (la revalidación previa al envío lo detectará).
    /// Si sale bien, sincroniza el carrito y avisa solo si algo cambió. Devuelve true si la carta se leyó.
    /// </summary>
    public async Task<bool> RevalidarEnSegundoPlanAsync(Guid sucursalId, CancellationToken ct = default)
    {
        if (Estado == EstadoCarta.Consultando || SucursalId != sucursalId)
        {
            return false;
        }

        var intento = _intento;
        try
        {
            var carta = await catalogo.ObtenerCartaSinCacheAsync(sucursalId, ct);
            if (intento != _intento || SucursalId != sucursalId || Estado == EstadoCarta.Consultando)
            {
                return false;
            }

            var cambio = Estado != EstadoCarta.Vigente || Carta?.Version != carta.Version || !ReferenceEquals(Carta, carta);
            Carta = carta;
            MensajeSesion = null;
            carrito.Sincronizar(carta);
            Estado = EstadoCarta.Vigente;
            if (cambio)
            {
                OnChange?.Invoke();
            }

            return true;
        }
        catch (SesionPedidoInvalidaException ex)
        {
            if (intento == _intento)
            {
                MensajeSesion = ex.Message;
                Estado = EstadoCarta.SesionInvalida;
                OnChange?.Invoke();
            }

            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return false;
        }
    }

    private async Task<bool> RevalidarAsync(Guid sucursalId, bool sinCache, CancellationToken ct)
    {
        var intento = ++_intento;
        if (SucursalId != sucursalId)
        {
            Carta = null;
        }

        SucursalId = sucursalId;
        Estado = EstadoCarta.Consultando;
        OnChange?.Invoke();

        try
        {
            var carta = sinCache
                ? await catalogo.ObtenerCartaSinCacheAsync(sucursalId, ct)
                : await catalogo.ObtenerCartaAsync(sucursalId, ct);
            if (intento != _intento)
            {
                return false;
            }

            Carta = carta;
            MensajeSesion = null;
            carrito.Sincronizar(carta);
            Estado = EstadoCarta.Vigente;
            OnChange?.Invoke();
            return true;
        }
        catch (SesionPedidoInvalidaException ex)
        {
            if (intento == _intento)
            {
                Carta = null;
                MensajeSesion = ex.Message;
                Estado = EstadoCarta.SesionInvalida;
                OnChange?.Invoke();
            }

            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                       || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            if (intento == _intento)
            {
                // El carrito NO se toca: se conserva para reintentar cuando vuelva la conexión.
                Estado = EstadoCarta.SinConexion;
                OnChange?.Invoke();
            }

            return false;
        }
    }
}
