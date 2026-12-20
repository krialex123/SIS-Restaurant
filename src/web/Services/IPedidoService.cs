using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Registro y consulta de pedidos en la web. En main (PR #35) ya existen POST /api/v1/public/pedidos y GET /api/v1/public/pedidos/{id};
/// esta rama usa el adaptador <c>Simulado/PedidoServiceSimulado</c> y la integración real con la API queda pendiente.
/// <para>Un problema de red (sin respuesta, tiempo agotado, 5xx) se informa con <see cref="HttpRequestException"/> o
/// <see cref="TaskCanceledException"/>: el resultado es incierto y se reintenta con la misma clave.</para>
/// </summary>
public interface IPedidoService
{
    /// <summary>True cuando los pedidos los atiende la simulación del navegador (no la API).</summary>
    bool EsSimulado { get; }

    /// <param name="contexto">Mesa validada. Un adaptador real usaría su token como autorización.</param>
    /// <param name="solicitud">Cuerpo del pedido.</param>
    /// <param name="claveIdempotencia">Cabecera Idempotency-Key. La misma clave con el mismo contenido devuelve el mismo pedido.</param>
    /// <param name="ct">Cancelación.</param>
    Task<ResultadoEnvioPedido> EnviarAsync(ContextoMesa contexto, SolicitudPedido solicitud, string claveIdempotencia,
        CancellationToken ct = default);

    /// <summary>Pedido propio de esa sesión de mesa y comensal; null si no existe o es de otra persona, atención o mesa.</summary>
    Task<PedidoDto?> ConsultarAsync(ContextoMesa contexto, Guid sesionComensalId, Guid pedidoId, CancellationToken ct = default);

    /// <summary>
    /// PROPUESTA (GET /api/v1/public/pedidos): pedidos propios del comensal en la atención vigente, con su estado y pago.
    /// Nunca devuelve pedidos de otros comensales de la mesa.
    /// </summary>
    Task<IReadOnlyList<PedidoDto>> ListarPropiosAsync(ContextoMesa contexto, Guid sesionComensalId, CancellationToken ct = default);
}

/// <summary>
/// El servidor rechazó la consulta o listado porque la sesión de mesa venció, la atención se cerró o el QR fue revocado.
/// En la API real corresponde a un 401/410; la interfaz pide volver a escanear el QR sin exponer pedidos previos.
/// </summary>
public sealed class SesionPedidoInvalidaException(EstadoSesionMesa estado, string mensaje) : Exception(mensaje)
{
    public EstadoSesionMesa Estado { get; } = estado;
}

/// <summary>
/// La paginación de <c>GET /api/v1/public/pedidos</c> se interrumpió antes de recuperar todas las páginas.
/// La interfaz no debe mostrar importes parciales como definitivos.
/// </summary>
public sealed class ListadoPedidosIncompletoException(int paginasLeidas, int pedidosParciales, string mensaje, Exception? interna = null)
    : Exception(mensaje, interna)
{
    public int PaginasLeidas { get; } = paginasLeidas;
    public int PedidosParciales { get; } = pedidosParciales;
}

/// <summary>
/// El servidor respondió 200/201 al registrar el pedido pero el cuerpo está vacío, malformado o sin identificador válido.
/// El pedido pudo haberse registrado: se conserva el envío pendiente con la misma clave de idempotencia y el carrito.
/// </summary>
public sealed class RespuestaPedidoInciertaException(string mensaje, Exception? interna = null)
    : Exception(mensaje, interna);

/// <summary>
/// La consulta individual (<c>GET /api/v1/public/pedidos/{id}</c>) respondió HTTP 200, pero el cuerpo no se puede interpretar
/// como el pedido solicitado: vacío, JSON malformado, <c>null</c>, identificador ausente, vacío o distinto del solicitado.
/// No significa que el pedido no exista ni que haya cambiado de estado o pago; la pantalla ofrece volver a consultar.
/// </summary>
public sealed class ConsultaPedidoInvalidaException(string mensaje, Exception? interna = null)
    : Exception(mensaje, interna);
