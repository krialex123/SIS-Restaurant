using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador REAL de pedidos contra la API:
/// <list type="bullet">
/// <item><c>POST /api/v1/public/pedidos</c> con <c>Authorization: Bearer &lt;token de comensal&gt;</c> e <c>Idempotency-Key</c> (GUID D).</item>
/// <item><c>GET /api/v1/public/pedidos/{id}</c> con el mismo Bearer.</item>
/// <item><c>GET /api/v1/public/pedidos?pagina=1&amp;limite=50</c> con el mismo Bearer (deduplica por <c>id</c>).</item>
/// </list>
/// Nunca utiliza el token del QR como credencial de pedidos. Los fallos de red y 5xx se propagan como
/// <see cref="HttpRequestException"/> para conservar la clave y reintentar sin duplicar.
/// </summary>
public sealed class PedidoServiceApi(HttpClient http) : IPedidoService
{
    public const string Ruta = "api/v1/public/pedidos";
    public const int PaginaPorDefecto = 1;
    public const int LimitePorDefecto = 50;
    public const int MaximoLineas = 100;
    public const int MaximoCantidadPorLinea = 20;
    public const int MaximoTexto = 140;

    private static readonly JsonSerializerOptions JsonOpciones = CrearOpciones();

    public bool EsSimulado => false;

    public async Task<ResultadoEnvioPedido> EnviarAsync(
        ContextoMesa contexto,
        SolicitudPedido solicitud,
        string claveIdempotencia,
        CancellationToken ct = default)
    {
        if (!contexto.TieneSesion || string.IsNullOrWhiteSpace(contexto.TokenComensal))
        {
            return new ResultadoEnvioPedido(EstadoEnvio.SesionInvalida,
                Mensaje: MensajesQr.Sesion(EstadoSesionMesa.SinSesion),
                Sesion: EstadoSesionMesa.SinSesion);
        }

        if (!Guid.TryParseExact(claveIdempotencia, "D", out var claveGuid) || claveGuid == Guid.Empty)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.Invalido,
                Mensaje: "La referencia del envío no es válida. Vuelve a intentar desde la revisión.");
        }

        var (normalizada, errorValidacion) = NormalizarYValidar(solicitud);
        if (normalizada is null)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.Invalido, Mensaje: errorValidacion);
        }

        using var peticion = new HttpRequestMessage(HttpMethod.Post, Ruta)
        {
            Content = JsonContent.Create(normalizada, options: JsonOpciones),
        };
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", contexto.TokenComensal);
        peticion.Headers.TryAddWithoutValidation("Idempotency-Key", claveGuid.ToString("D"));

        using var respuesta = await http.SendAsync(peticion, ct);

        if (respuesta.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK)
        {
            var pedido = await LeerPedidoAsync(respuesta, ct);
            return new ResultadoEnvioPedido(
                EstadoEnvio.Registrado,
                Pedido: pedido,
                Repetido: respuesta.StatusCode == HttpStatusCode.OK);
        }

        if (respuesta.StatusCode == HttpStatusCode.Conflict)
        {
            return await InterpretarConflictoAsync(respuesta, ct);
        }

        if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.SesionInvalida,
                Mensaje: MensajesQr.Sesion(EstadoSesionMesa.Vencida),
                Sesion: EstadoSesionMesa.Vencida);
        }

        if (respuesta.StatusCode == HttpStatusCode.Gone)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.SesionInvalida,
                Mensaje: MensajesQr.Sesion(EstadoSesionMesa.QrRevocado),
                Sesion: EstadoSesionMesa.QrRevocado);
        }

        if (respuesta.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.Invalido,
                Mensaje: "Revisa tu pedido (entre 1 y 100 líneas, 1 a 20 unidades por plato, notas de hasta 140 caracteres y pago en caja). No se registró nada y conservamos tu carrito.");
        }

        // 503 u otro 5xx: resultado incierto -> HttpRequestException para que EnvioPedidoState conserve clave y reintente.
        throw new HttpRequestException($"La API respondió {(int)respuesta.StatusCode} al registrar el pedido.", null, respuesta.StatusCode);
    }

    public async Task<PedidoDto?> ConsultarAsync(
        ContextoMesa contexto,
        Guid sesionComensalId,
        Guid pedidoId,
        CancellationToken ct = default)
    {
        var bearer = ExigirBearer(contexto, sesionComensalId);
        using var peticion = new HttpRequestMessage(HttpMethod.Get, $"{Ruta}/{pedidoId:D}");
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        using var respuesta = await http.SendAsync(peticion, ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        VerificarAutorizacion(respuesta.StatusCode);
        respuesta.EnsureSuccessStatusCode();
        return await LeerPedidoAsync(respuesta, ct);
    }

    public async Task<IReadOnlyList<PedidoDto>> ListarPropiosAsync(
        ContextoMesa contexto,
        Guid sesionComensalId,
        CancellationToken ct = default)
    {
        var bearer = ExigirBearer(contexto, sesionComensalId);
        using var peticion = new HttpRequestMessage(HttpMethod.Get, $"{Ruta}?pagina={PaginaPorDefecto}&limite={LimitePorDefecto}");
        peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        using var respuesta = await http.SendAsync(peticion, ct);
        VerificarAutorizacion(respuesta.StatusCode);
        respuesta.EnsureSuccessStatusCode();

        var recibidos = await respuesta.Content.ReadFromJsonAsync<List<PedidoApiDto>>(JsonOpciones, ct) ?? [];
        var vistos = new HashSet<Guid>();
        var resultado = new List<PedidoDto>(recibidos.Count);
        foreach (var item in recibidos)
        {
            if (vistos.Add(item.Id))
            {
                resultado.Add(MapearPedido(item));
            }
        }

        return resultado;
    }

    /// <summary>
    /// Valida las reglas del contrato y combina líneas con producto y observación idénticos (tras recortar espacios).
    /// </summary>
    internal static (SolicitudPedido? Solicitud, string? Error) NormalizarYValidar(SolicitudPedido solicitud)
    {
        if (solicitud.VersionCarta <= 0)
        {
            return (null, "La versión de la carta no es válida. Actualiza la carta e inténtalo otra vez.");
        }

        if (!string.Equals(solicitud.MedioPago, MediosPago.Caja, StringComparison.Ordinal))
        {
            return (null, "Hoy solo está habilitado el pago en caja. Elige pago en caja para continuar.");
        }

        var comentario = string.IsNullOrWhiteSpace(solicitud.Comentario) ? null : solicitud.Comentario.Trim();
        if (comentario is { Length: > MaximoTexto })
        {
            return (null, $"El comentario no puede superar los {MaximoTexto} caracteres.");
        }

        if (solicitud.Lineas is null || solicitud.Lineas.Count == 0)
        {
            return (null, "Agrega al menos un producto para enviar tu pedido.");
        }

        var combinadas = new List<LineaSolicitudPedido>(solicitud.Lineas.Count);
        var indices = new Dictionary<(Guid ProductoId, string Obs), int>();

        foreach (var linea in solicitud.Lineas)
        {
            if (linea.ProductoId == Guid.Empty || linea.Cantidad < 1)
            {
                return (null, "Revisa las cantidades del carrito (mínimo 1 unidad por plato).");
            }

            var obs = string.IsNullOrWhiteSpace(linea.Observacion) ? null : linea.Observacion.Trim();
            if (obs is { Length: > MaximoTexto })
            {
                return (null, $"Cada observación debe tener como máximo {MaximoTexto} caracteres.");
            }

            var clave = (linea.ProductoId, obs ?? "");
            if (indices.TryGetValue(clave, out var pos))
            {
                var existente = combinadas[pos];
                var nuevaCantidad = existente.Cantidad + linea.Cantidad;
                if (nuevaCantidad > MaximoCantidadPorLinea)
                {
                    return (null, $"No puedes pedir más de {MaximoCantidadPorLinea} unidades de un mismo plato con la misma observación.");
                }

                combinadas[pos] = existente with { Cantidad = nuevaCantidad };
            }
            else
            {
                if (linea.Cantidad > MaximoCantidadPorLinea)
                {
                    return (null, $"No puedes pedir más de {MaximoCantidadPorLinea} unidades por línea.");
                }

                indices[clave] = combinadas.Count;
                combinadas.Add(new LineaSolicitudPedido(linea.ProductoId, linea.Cantidad, obs));
            }
        }

        if (combinadas.Count > MaximoLineas)
        {
            return (null, $"Un pedido puede tener como máximo {MaximoLineas} líneas.");
        }

        return (solicitud with { Comentario = comentario, Lineas = combinadas }, null);
    }

    private static string ExigirBearer(ContextoMesa contexto, Guid sesionComensalId)
    {
        if (!contexto.TieneSesion || string.IsNullOrWhiteSpace(contexto.TokenComensal))
        {
            throw new SesionPedidoInvalidaException(EstadoSesionMesa.SinSesion, MensajesQr.Sesion(EstadoSesionMesa.SinSesion));
        }

        if (contexto.SesionComensalId != sesionComensalId)
        {
            throw new SesionPedidoInvalidaException(EstadoSesionMesa.ComensalNoRegistrado, MensajesQr.Sesion(EstadoSesionMesa.ComensalNoRegistrado));
        }

        return contexto.TokenComensal;
    }

    private static void VerificarAutorizacion(HttpStatusCode status)
    {
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new SesionPedidoInvalidaException(EstadoSesionMesa.Vencida, MensajesQr.Sesion(EstadoSesionMesa.Vencida));
        }

        if (status == HttpStatusCode.Gone)
        {
            throw new SesionPedidoInvalidaException(EstadoSesionMesa.QrRevocado, MensajesQr.Sesion(EstadoSesionMesa.QrRevocado));
        }
    }

    private static async Task<PedidoDto> LeerPedidoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        var dto = await respuesta.Content.ReadFromJsonAsync<PedidoApiDto>(JsonOpciones, ct)
                  ?? throw new InvalidOperationException("La API devolvió una respuesta vacía para el pedido.");
        return MapearPedido(dto);
    }

    private static async Task<ResultadoEnvioPedido> InterpretarConflictoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        ConflictoApi? conflicto = null;
        try
        {
            conflicto = await respuesta.Content.ReadFromJsonAsync<ConflictoApi>(JsonOpciones, ct);
        }
        catch (JsonException)
        {
            // Cuerpo no JSON: se trata como conflicto genérico.
        }

        if (string.Equals(conflicto?.Codigo, "carta_cambiada", StringComparison.OrdinalIgnoreCase))
        {
            var cambios = conflicto?.Cambios?
                .Select(c => new CambioProducto(c.ProductoId, c.Nombre ?? "", c.PrecioNuevo, c.Disponible))
                .ToList() ?? [];
            return new ResultadoEnvioPedido(
                EstadoEnvio.CartaCambiada,
                Cambios: cambios,
                Mensaje: "La carta cambió antes de registrar tu pedido. Revisa precios y disponibilidad y confirma de nuevo.");
        }

        if (string.Equals(conflicto?.Codigo, "conflicto_idempotencia", StringComparison.OrdinalIgnoreCase))
        {
            return new ResultadoEnvioPedido(
                EstadoEnvio.ConflictoIdempotencia,
                Mensaje: "Esa referencia ya corresponde a otro envío. Consulta «Mis pedidos» o verifica con caja antes de enviar un nuevo pedido.");
        }

        return new ResultadoEnvioPedido(
            EstadoEnvio.Invalido,
            Mensaje: "No se pudo registrar el pedido por un conflicto en el servidor. Revisa tu carrito e inténtalo de nuevo.");
    }

    private static PedidoDto MapearPedido(PedidoApiDto p) => new(
        Id: p.Id,
        Numero: p.Numero,
        SucursalId: p.SucursalId,
        Sede: p.Sede,
        MesaNumero: p.MesaNumero,
        RegistradoUtc: p.RegistradoUtc,
        Moneda: p.Moneda,
        Total: p.Total,
        MedioPago: p.MedioPago,
        Estado: ParsearEstadoPedido(p.Estado),
        EstadoPago: ParsearEstadoPago(p.EstadoPago),
        MotivoRechazo: string.IsNullOrWhiteSpace(p.MotivoRechazo) ? null : p.MotivoRechazo,
        Comentario: string.IsNullOrWhiteSpace(p.Comentario) ? null : p.Comentario,
        Lineas: (p.Lineas ?? []).Select(l => new LineaPedidoDto(
            l.ProductoId,
            l.Nombre,
            l.Cantidad,
            l.PrecioUnitario,
            string.IsNullOrWhiteSpace(l.Observacion) ? null : l.Observacion)).ToList(),
        ModalidadCobro: p.ModalidadCobro,
        CobroNumero: p.CobroNumero,
        PagadoUtc: p.PagadoUtc);

    public static EstadoPedido ParsearEstadoPedido(string? valor) => valor?.Trim().ToLowerInvariant() switch
    {
        "pendienteaceptacion" or "enviado" => EstadoPedido.Enviado,
        "aceptado" => EstadoPedido.Aceptado,
        "enpreparacion" or "en_preparacion" => EstadoPedido.EnPreparacion,
        "listo" => EstadoPedido.Listo,
        "entregado" => EstadoPedido.Entregado,
        "finalizado" => EstadoPedido.Finalizado,
        "rechazado" => EstadoPedido.Rechazado,
        "cancelado" => EstadoPedido.Cancelado,
        _ => EstadoPedido.Enviado,
    };

    public static EstadoPago ParsearEstadoPago(string? valor) => valor?.Trim().ToLowerInvariant() switch
    {
        "pagado" => EstadoPago.Pagado,
        _ => EstadoPago.PendienteEnCaja,
    };

    private static JsonSerializerOptions CrearOpciones() => new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record ConflictoApi(string? Codigo, long? VersionCarta, List<CambioApi>? Cambios);

    private sealed record CambioApi(Guid ProductoId, string? Nombre, decimal? PrecioNuevo, bool Disponible);

    private sealed record LineaPedidoApiDto(
        Guid ProductoId,
        string Nombre,
        int Cantidad,
        decimal PrecioUnitario,
        string? Observacion,
        decimal Subtotal);

    private sealed record PedidoApiDto(
        Guid Id,
        string Numero,
        Guid SucursalId,
        string Sede,
        int MesaNumero,
        DateTimeOffset RegistradoUtc,
        string Moneda,
        decimal Total,
        string MedioPago,
        string Estado,
        string EstadoPago,
        string? MotivoRechazo,
        string? Comentario,
        List<LineaPedidoApiDto>? Lineas,
        ModalidadPago? ModalidadCobro,
        string? CobroNumero,
        DateTimeOffset? PagadoUtc);
}
