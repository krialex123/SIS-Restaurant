using System.Text.Json.Serialization;

namespace SisRestaurant.Web.Models;

// Contratos de pedidos de la web. En main (PR #35) ya existen POST /api/v1/public/pedidos y GET /api/v1/public/pedidos/{id}
// (ver src/web/docs/CONTRATOS-PR32.md para la auditoría de campos). Siguen pendientes el listado propio de pedidos y los cobros de caja;
// en esta rama todo corre en PedidoServiceSimulado dentro del navegador.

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

/// <summary>
/// Modalidades de cobro desde el POS (revisión del PR #32). Un pedido se cobra una sola vez, con una sola modalidad.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ModalidadPago>))]
public enum ModalidadPago
{
    /// <summary>Cada comensal paga sus propios pedidos.</summary>
    Individual,

    /// <summary>Una persona paga varios pedidos seleccionados (de uno o varios comensales de la misma atención).</summary>
    Agrupado,

    /// <summary>Una persona paga todos los consumos pendientes de la mesa.</summary>
    MesaCompleta,

    /// <summary>Integración futura con una pasarela de pagos. Hoy deshabilitada.</summary>
    Online,
}

/// <summary>Línea del pedido tal como la registró el servidor: precio unitario histórico (validado).</summary>
public sealed record LineaPedidoDto(Guid ProductoId, string Nombre, int Cantidad, decimal PrecioUnitario, string? Observacion)
{
    public decimal Subtotal => PrecioUnitario * Cantidad;
}

/// <summary>Respuesta propuesta de POST /pedidos y GET /pedidos/{id}. <see cref="Total"/> lo calcula el servidor.</summary>
/// <param name="ModalidadCobro">Modalidad con la que caja cobró el pedido (null mientras esté pendiente).</param>
/// <param name="CobroNumero">Comprobante interno del cobro (varios pedidos comparten el mismo en una cuenta agrupada o de mesa).</param>
/// <param name="PagadoUtc">Momento del cobro.</param>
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
    IReadOnlyList<LineaPedidoDto> Lineas,
    ModalidadPago? ModalidadCobro = null,
    string? CobroNumero = null,
    DateTimeOffset? PagadoUtc = null)
{
    /// <summary>Ya no cambiará: rechazado, o entregado y cobrado. El seguimiento deja de consultar.</summary>
    [JsonIgnore]
    public bool EsFinal => Estado == EstadoPedido.Rechazado
                           || (Estado == EstadoPedido.Entregado && EstadoPago == EstadoPago.Pagado);

    /// <summary>Se puede cobrar: no fue rechazado y todavía no se pagó.</summary>
    [JsonIgnore]
    public bool PendienteDePago => Estado != EstadoPedido.Rechazado && EstadoPago == EstadoPago.PendienteEnCaja;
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

    /// <summary>401/403: QR revocado, sesión vencida, atención cerrada o de otra mesa. Nada se registró.</summary>
    SesionInvalida,

    /// <summary>409/423: el restaurante no recibe pedidos. Nada se registró.</summary>
    RestauranteNoDisponible,

    /// <summary>422: cantidades, observaciones, comentario o medio de pago fuera de las reglas.</summary>
    Invalido,

    /// <summary>409: la misma Idempotency-Key llegó con otro contenido.</summary>
    ConflictoIdempotencia,

    /// <summary>403: la Idempotency-Key existe, pero es de otra mesa, atención o comensal. No se devuelve ningún dato del pedido.</summary>
    NoAutorizado,

    /// <summary>Error al persistir el pedido (almacenamiento fallido en simulación o 5xx). Nada quedó registrado; se puede reintentar con la misma clave.</summary>
    ErrorAlmacenamiento,
}

public sealed record ResultadoEnvioPedido(
    EstadoEnvio Estado,
    PedidoDto? Pedido = null,
    IReadOnlyList<CambioProducto>? Cambios = null,
    string? Mensaje = null,
    bool Repetido = false,
    EstadoSesionMesa? Sesion = null);

/// <summary>
/// PROPUESTA (POST /api/v1/pos/cobros, lo usa el POS, no la web del cliente). La clave de reintento va en Idempotency-Key.
/// </summary>
/// <param name="SucursalId">Sede de la mesa.</param>
/// <param name="MesaId">Mesa (identidad permanente).</param>
/// <param name="SesionMesaId">Atención que se cobra.</param>
/// <param name="Modalidad">Modalidad de cobro.</param>
/// <param name="PedidoIds">Pedidos a cobrar. Individual: vacío = todos los pendientes del comensal. Mesa completa: se ignora.</param>
/// <param name="SesionComensalId">Comensal que paga sus pedidos (solo pago individual).</param>
public sealed record SolicitudCobro(
    Guid SucursalId,
    Guid MesaId,
    Guid SesionMesaId,
    ModalidadPago Modalidad,
    IReadOnlyList<Guid> PedidoIds,
    Guid? SesionComensalId = null);

public enum EstadoCobro
{
    Registrado,

    /// <summary>Algún pedido ya fue cobrado: no se registra un segundo cobro.</summary>
    YaCobrado,

    /// <summary>Algún pedido fue rechazado por el restaurante: no se cobra.</summary>
    PedidoNoCobrable,

    /// <summary>No hay consumos pendientes que cobrar.</summary>
    SinPedidosPendientes,

    /// <summary>Pago en línea: integración futura con pasarela.</summary>
    ModalidadNoHabilitada,

    /// <summary>Datos inconsistentes (pedido de otra mesa, atención o comensal).</summary>
    Invalido,

    /// <summary>No se pudo guardar el cobro en el almacenamiento; el estado en memoria se revirtió.</summary>
    ErrorAlmacenamiento,
}

public sealed record ResultadoCobro(
    EstadoCobro Estado,
    string? CobroNumero = null,
    decimal Total = 0,
    IReadOnlyList<Guid>? PedidoIds = null,
    string? Mensaje = null,
    bool Repetido = false);

/// <summary>Textos de las modalidades de pago.</summary>
public static class ModalidadesPago
{
    /// <summary>El pago en línea queda deshabilitado hasta integrar una pasarela (ver <see cref="MediosPago.PasarelaOnlineHabilitada"/>).</summary>
    public static bool Habilitada(ModalidadPago modalidad) => modalidad != ModalidadPago.Online || MediosPago.PasarelaOnlineHabilitada;

    public static string Etiqueta(ModalidadPago modalidad) => modalidad switch
    {
        ModalidadPago.Individual => "Pago individual",
        ModalidadPago.Agrupado => "Pago agrupado",
        ModalidadPago.MesaCompleta => "Pago de mesa completa",
        _ => "Pago en línea",
    };

    public static string Descripcion(ModalidadPago modalidad) => modalidad switch
    {
        ModalidadPago.Individual => "Cada comensal paga sus propios pedidos.",
        ModalidadPago.Agrupado => "Una persona paga varios pedidos seleccionados.",
        ModalidadPago.MesaCompleta => "Una persona paga todos los consumos pendientes de la mesa.",
        _ => "Integración futura mediante una pasarela de pagos.",
    };
}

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

    /// <summary>Texto del pago según el pedido: modalidad del cobro, entregado sin pagar o rechazado (no se cobra).</summary>
    public static string Pago(PedidoDto pedido) => pedido switch
    {
        { Estado: EstadoPedido.Rechazado, EstadoPago: EstadoPago.PendienteEnCaja } => "Sin cobro (pedido rechazado)",
        { EstadoPago: EstadoPago.Pagado, ModalidadCobro: ModalidadPago.Individual } => "Pagado individualmente en caja (DEMO)",
        { EstadoPago: EstadoPago.Pagado, ModalidadCobro: ModalidadPago.Agrupado } => "Pagado en una cuenta agrupada (DEMO)",
        { EstadoPago: EstadoPago.Pagado, ModalidadCobro: ModalidadPago.MesaCompleta } => "Pagado con la cuenta de la mesa completa (DEMO)",
        { EstadoPago: EstadoPago.Pagado, ModalidadCobro: ModalidadPago.Online } => "Pagado en línea (DEMO)",
        { Estado: EstadoPedido.Entregado, EstadoPago: EstadoPago.PendienteEnCaja } => "Entregado · pago pendiente en caja",
        _ => Pago(pedido.EstadoPago),
    };

    /// <summary>Pasos que se muestran en la línea de tiempo (el rechazo se muestra aparte).</summary>
    public static IReadOnlyList<EstadoPedido> Pasos { get; } =
        [EstadoPedido.Enviado, EstadoPedido.Aceptado, EstadoPedido.EnPreparacion, EstadoPedido.Listo, EstadoPedido.Entregado];
}
