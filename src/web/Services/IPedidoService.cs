using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Registro y consulta de pedidos. Contrato PROPUESTO (POST /api/v1/public/pedidos y GET /api/v1/public/pedidos/{id}),
/// pendiente de acordar con Alexander. Hoy solo existe el adaptador <c>Simulado/PedidoServiceSimulado</c>.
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
