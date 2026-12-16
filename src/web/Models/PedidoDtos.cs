using System.Text.Json.Serialization;

namespace SisRestaurant.Web.Models;

// PROPUESTA (entrega 2, Fase 2). POST /api/v1/public/pedidos y GET /api/v1/public/pedidos/{id} NO existen todavía
// en la API ni en la rama feature/fase-02-backend. Los nombres siguen el cuerpo de ejemplo de la guía
// (versionCarta, medioPago, comentario, lineas[productoId, cantidad, observacion]) más la identificación de la sesión
// de mesa y del comensal que pidió la revisión del PR #31. Todo es provisional hasta acordarlo con Alexander;
// hoy lo atiende PedidoServiceSimulado dentro del navegador.

/// <summary>Línea enviada. El precio NO viaja: el servidor recalcula el total con la carta vigente.</summary>
public sealed record LineaSolicitudPedido(Guid ProductoId, int Cantidad, string? Observacion);

/// <summary>Cuerpo propuesto para registrar un pedido. La clave de reintento va en la cabecera Idempotency-Key.</summary>
public sealed record SolicitudPedido(
    Guid SesionMesaId,
    Guid SesionComensalId,
    long VersionCarta,
    string MedioPago,
    string? Comentario,
    IReadOnlyList<LineaSolicitudPedido> Lineas);

/// <summary>Estado operativo que comparten caja y cocina. El pago tiene su propio estado (<see cref="EstadoPago"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EstadoPedido>))]
public enum EstadoPedido
{
    /// <summary>Registrado en el servidor; caja todavía no lo acepta.</summary>
    Enviado,
    Aceptado,
    EnPreparacion,
    Listo,
    Entregado,
    Rechazado,
}

[JsonConverter(typeof(JsonStringEnumConverter<EstadoPago>))]
public enum EstadoPago
{
    /// <summary>Pago en caja todavía no registrado.</summary>
    PendienteEnCaja,

    /// <summary>Caja registró el cobro (en la demo es simulado: no hay pago real).</summary>
    Pagado,
}

/// <summary>Línea del pedido tal como la registró el servidor: precio unitario histórico (validado).</summary>
public sealed record LineaPedidoDto(Guid ProductoId, string Nombre, int Cantidad, decimal PrecioUnitario, string? Observacion)
{
    public decimal Subtotal => PrecioUnitario * Cantidad;
}

/// <summary>Respuesta propuesta de POST /pedidos y GET /pedidos/{id}. <see cref="Total"/> lo calcula el servidor.</summary>
public sealed record PedidoDto(
    Guid Id,
    string Numero,
    Guid SucursalId,
    string Sede,
    int MesaNumero,
    DateTimeOffset RegistradoUtc,
    string Moneda,
    decimal Total,
    string MedioPago,
    EstadoPedido Estado,
    EstadoPago EstadoPago,
    string? MotivoRechazo,
    string? Comentario,
    IReadOnlyList<LineaPedidoDto> Lineas)
{
    /// <summary>Ya no cambiará: rechazado, o entregado y cobrado. El seguimiento deja de consultar.</summary>
    [JsonIgnore]
    public bool EsFinal => Estado == EstadoPedido.Rechazado
                           || (Estado == EstadoPedido.Entregado && EstadoPago == EstadoPago.Pagado);
}

/// <summary>Producto del pedido que cambió en la carta vigente (precio, agotado o ya no publicado).</summary>
public sealed record CambioProducto(Guid ProductoId, string Nombre, decimal? PrecioNuevo, bool Disponible);

/// <summary>Respuesta del servidor al registrar. Un fallo de red NO es un estado: llega como excepción (envío incierto).</summary>
public enum EstadoEnvio
{
    /// <summary>201, o 200 si la misma Idempotency-Key ya había registrado el pedido.</summary>
    Registrado,

    /// <summary>409: cambió la versión de la carta, un precio o la disponibilidad. Nada se registró.</summary>
    CartaCambiada,

    /// <summary>401/403: QR revocado, sesión vencida o de otra mesa. Nada se registró.</summary>
    SesionInvalida,

    /// <summary>409/423: el restaurante no recibe pedidos. Nada se registró.</summary>
    RestauranteNoDisponible,

    /// <summary>422: cantidades, observaciones, comentario o medio de pago fuera de las reglas.</summary>
    Invalido,

    /// <summary>409: la misma Idempotency-Key llegó con otro contenido.</summary>
    ConflictoIdempotencia,
}

public sealed record ResultadoEnvioPedido(
    EstadoEnvio Estado,
    PedidoDto? Pedido = null,
    IReadOnlyList<CambioProducto>? Cambios = null,
    string? Mensaje = null,
    bool Repetido = false);

/// <summary>Textos de estado para el cliente. Siempre con texto, no solo color.</summary>
public static class TextosPedido
{
    public static string Estado(EstadoPedido estado) => estado switch
    {
        EstadoPedido.Enviado => "Enviado · esperando a caja",
        EstadoPedido.Aceptado => "Aceptado por caja",
        EstadoPedido.EnPreparacion => "En preparación",
        EstadoPedido.Listo => "Listo para servir",
        EstadoPedido.Entregado => "Entregado",
        EstadoPedido.Rechazado => "Rechazado por caja",
        _ => estado.ToString(),
    };

    public static string Pago(EstadoPago pago) => pago switch
    {
        EstadoPago.Pagado => "Pago registrado en caja (DEMO)",
        _ => "Pendiente · se paga en caja",
    };

    /// <summary>Texto del pago según el pedido: un pedido rechazado no se cobra.</summary>
    public static string Pago(PedidoDto pedido)
        => pedido.Estado == EstadoPedido.Rechazado && pedido.EstadoPago == EstadoPago.PendienteEnCaja
            ? "Sin cobro (pedido rechazado)"
            : Pago(pedido.EstadoPago);

    /// <summary>Pasos que se muestran en la línea de tiempo (el rechazo se muestra aparte).</summary>
    public static IReadOnlyList<EstadoPedido> Pasos { get; } =
        [EstadoPedido.Enviado, EstadoPedido.Aceptado, EstadoPedido.EnPreparacion, EstadoPedido.Listo, EstadoPedido.Entregado];
}
