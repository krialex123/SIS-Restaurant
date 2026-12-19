using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador REAL de pedidos contra la API:
/// <list type="bullet">
/// <item><c>POST /api/v1/public/pedidos</c> con <c>Authorization: Bearer &lt;token de comensal&gt;</c> e <c>Idempotency-Key</c> (GUID D).</item>
/// <item><c>GET /api/v1/public/pedidos/{id}</c> con el mismo Bearer.</item>
/// <item><c>GET /api/v1/public/pedidos?pagina=N&amp;limite=50</c> con paginación completa, deduplicación por <c>id</c>,
/// coalescing de llamadas concurrentes y control de interrupciones parciales (<see cref="ListadoPedidosIncompletoException"/>).</item>
/// </list>
/// Los estados no reconocidos o vacíos se mapean explícitamente a <see cref="EstadoPedido.Desconocido"/> y
/// <see cref="EstadoPago.Desconocido"/> con registro de incidencia sin credenciales ni datos sensibles.
/// </summary>
public sealed class PedidoServiceApi(
    HttpClient http,
    ILogger<PedidoServiceApi>? logger = null,
    int limitePorPagina = PedidoServiceApi.LimitePorDefecto,
    int maximoPaginas = PedidoServiceApi.MaximoPaginasPorDefecto) : IPedidoService
{
    public const string Ruta = "api/v1/public/pedidos";
    public const int PaginaPorDefecto = 1;
    public const int LimitePorDefecto = 50;
    public const int MaximoPaginasPorDefecto = 100;
    public const int MaximoLineas = 100;
    public const int MaximoCantidadPorLinea = 20;
    public const int MaximoTexto = 140;

    private static readonly JsonSerializerOptions JsonOpciones = CrearOpciones();

    private readonly int _limite = Math.Clamp(limitePorPagina, 1, 100);
    private readonly int _maximoPaginas = Math.Max(1, maximoPaginas);
    private readonly object _bloqueoListado = new();
    private readonly Dictionary<string, Task<IReadOnlyList<PedidoDto>>> _listadosEnCurso = new(StringComparer.Ordinal);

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

        if (solicitud.SesionMesaId == Guid.Empty || solicitud.SesionComensalId == Guid.Empty
            || solicitud.SesionMesaId != contexto.SesionMesaId
            || solicitud.SesionComensalId != contexto.SesionComensalId)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.NoAutorizado,
                Mensaje: EnvioPedidoState.MensajeOtraAtencion,
                Sesion: EstadoSesionMesa.OtraMesa);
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
            var pedido = await LeerPedidoConfirmadoAsync(respuesta, ct);
            return new ResultadoEnvioPedido(
                EstadoEnvio.Registrado,
                Pedido: pedido,
                Repetido: respuesta.StatusCode == HttpStatusCode.OK);
        }

        if (respuesta.StatusCode == HttpStatusCode.Conflict)
        {
            return await InterpretarConflictoAsync(respuesta, ct);
        }

        if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Gone)
        {
            var (estadoSesion, mensajeSesion) = await ErrorSesionApi.InterpretarAsync(respuesta, ct);
            return new ResultadoEnvioPedido(EstadoEnvio.SesionInvalida, Mensaje: mensajeSesion, Sesion: estadoSesion);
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

        await VerificarAutorizacionAsync(respuesta, ct);
        respuesta.EnsureSuccessStatusCode();
        return await LeerPedidoAsync(respuesta, pedidoId, ct);
    }

    /// <summary>
    /// Recupera todas las páginas de pedidos del comensal, deduplica por <c>id</c> y evita consultas simultáneas
    /// duplicadas para la misma sesión. Si una página intermedia falla, lanza <see cref="ListadoPedidosIncompletoException"/>
    /// para evitar presentar importes parciales como definitivos.
    /// </summary>
    public Task<IReadOnlyList<PedidoDto>> ListarPropiosAsync(
        ContextoMesa contexto,
        Guid sesionComensalId,
        CancellationToken ct = default)
    {
        var bearer = ExigirBearer(contexto, sesionComensalId);
        var claveCoalescing = $"{contexto.ClaveComensal}:{HuellaCorta(bearer)}";

        Task<IReadOnlyList<PedidoDto>> tarea;
        TaskCompletionSource<IReadOnlyList<PedidoDto>>? tcsPropio = null;

        lock (_bloqueoListado)
        {
            if (!_listadosEnCurso.TryGetValue(claveCoalescing, out tarea!))
            {
                tcsPropio = new TaskCompletionSource<IReadOnlyList<PedidoDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
                tarea = tcsPropio.Task;
                _listadosEnCurso[claveCoalescing] = tarea;
            }
        }

        if (tcsPropio is not null)
        {
            // Se registra ANTES de iniciar y corre con CancellationToken.None para que cancelar el 1.er solicitante no aborte al 2.º.
            _ = EjecutarYCompletarListadoAsync(claveCoalescing, bearer, tarea, tcsPropio);
        }

        return ct.CanBeCanceled ? tarea.WaitAsync(ct) : tarea;
    }

    private async Task EjecutarYCompletarListadoAsync(
        string claveCoalescing,
        string bearer,
        Task<IReadOnlyList<PedidoDto>> tareaRegistrada,
        TaskCompletionSource<IReadOnlyList<PedidoDto>> tcs)
    {
        try
        {
            var resultado = await EjecutarListadoPaginadoAsync(bearer, CancellationToken.None);
            RemoverListadoSiCoincide(claveCoalescing, tareaRegistrada);
            tcs.TrySetResult(resultado);
        }
        catch (Exception ex)
        {
            RemoverListadoSiCoincide(claveCoalescing, tareaRegistrada);
            tcs.TrySetException(ex);
        }
    }

    private void RemoverListadoSiCoincide(string clave, Task<IReadOnlyList<PedidoDto>> tareaRegistrada)
    {
        lock (_bloqueoListado)
        {
            if (_listadosEnCurso.TryGetValue(clave, out var actual) && ReferenceEquals(actual, tareaRegistrada))
            {
                _listadosEnCurso.Remove(clave);
            }
        }
    }

    private async Task<IReadOnlyList<PedidoDto>> EjecutarListadoPaginadoAsync(
        string bearer,
        CancellationToken ct)
    {
        var resultado = new List<PedidoDto>();
        var vistos = new HashSet<Guid>();
        var paginasLeidas = 0;

        for (var pagina = PaginaPorDefecto; pagina <= _maximoPaginas; pagina++)
        {
            List<PedidoApiDto?> recibidos;
            try
            {
                using var peticion = new HttpRequestMessage(HttpMethod.Get, $"{Ruta}?pagina={pagina}&limite={_limite}");
                peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

                using var respuesta = await http.SendAsync(peticion, ct);
                await VerificarAutorizacionAsync(respuesta, ct);
                respuesta.EnsureSuccessStatusCode();
                recibidos = await LeerPaginaPedidosAsync(respuesta, pagina, paginasLeidas, resultado.Count, ct);
            }
            catch (SesionPedidoInvalidaException)
            {
                throw;
            }
            catch (ListadoPedidosIncompletoException)
            {
                throw;
            }
            catch (Exception ex) when (paginasLeidas > 0 && (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested)))
            {
                logger?.LogWarning("Interrupción al paginar pedidos en página {Pagina} tras leer {PaginasLeidas} página(s).", pagina, paginasLeidas);
                throw new ListadoPedidosIncompletoException(
                    paginasLeidas,
                    resultado.Count,
                    "No pudimos cargar todos tus pedidos por una interrupción de conexión. No mostramos totales parciales para evitar importes incorrectos.",
                    ex);
            }

            paginasLeidas++;
            var nuevosEnPagina = 0;
            foreach (var item in recibidos)
            {
                if (item is null)
                {
                    RegistrarIncidencia("pedido", "(elemento_nulo_en_pagina)", Guid.Empty);
                    throw new ListadoPedidosIncompletoException(
                        paginasLeidas,
                        resultado.Count,
                        "Recibimos un registro incompleto al consultar tus pedidos. Para evitar totales incorrectos, reintenta la consulta.");
                }

                var mapeado = MapearPedido(item);
                if (mapeado is null)
                {
                    throw new ListadoPedidosIncompletoException(
                        paginasLeidas,
                        resultado.Count,
                        "Recibimos un pedido sin identificador válido. Para evitar totales incorrectos, reintenta la consulta.");
                }

                if (vistos.Add(mapeado.Id))
                {
                    resultado.Add(mapeado);
                    nuevosEnPagina++;
                }
            }

            if (recibidos.Count < _limite)
            {
                return resultado;
            }

            if (nuevosEnPagina == 0)
            {
                logger?.LogWarning("La página {Pagina} no aportó pedidos nuevos; se detiene la paginación como incompleta.", pagina);
                throw new ListadoPedidosIncompletoException(
                    paginasLeidas,
                    resultado.Count,
                    "No pudimos completar la lista de tus pedidos. Reintenta para ver los totales completos.");
            }
        }

        logger?.LogWarning("Se alcanzó el límite de seguridad de {MaxPaginas} páginas al listar pedidos.", _maximoPaginas);
        throw new ListadoPedidosIncompletoException(
            paginasLeidas,
            resultado.Count,
            "Hay más pedidos de los que pudimos recuperar en una sola consulta. Consulta con caja o reintenta.");
    }

    private async Task<List<PedidoApiDto?>> LeerPaginaPedidosAsync(
        HttpResponseMessage respuesta,
        int pagina,
        int paginasLeidas,
        int pedidosParciales,
        CancellationToken ct)
    {
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(cuerpo))
        {
            logger?.LogWarning("Respuesta vacía al listar pedidos en página {Pagina}.", pagina);
            throw new ListadoPedidosIncompletoException(
                paginasLeidas,
                pedidosParciales,
                "La API devolvió una respuesta vacía al consultar tus pedidos. Para evitar totales incorrectos, reintenta.");
        }

        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                logger?.LogWarning("Respuesta no es un arreglo JSON en página {Pagina} (tipo {Tipo}).", pagina, doc.RootElement.ValueKind);
                throw new ListadoPedidosIncompletoException(
                    paginasLeidas,
                    pedidosParciales,
                    "No pudimos interpretar la lista de tus pedidos. Para evitar totales incorrectos, reintenta.");
            }

            if (doc.RootElement.GetArrayLength() == 0)
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<PedidoApiDto?>>(cuerpo, JsonOpciones) ?? [];
        }
        catch (JsonException ex)
        {
            logger?.LogWarning("JSON malformado al listar pedidos en página {Pagina}.", pagina);
            throw new ListadoPedidosIncompletoException(
                paginasLeidas,
                pedidosParciales,
                "No pudimos interpretar la lista de tus pedidos. Para evitar totales incorrectos, reintenta.",
                ex);
        }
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

    private static async Task VerificarAutorizacionAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Gone)
        {
            var (estado, mensaje) = await ErrorSesionApi.InterpretarAsync(respuesta, ct);
            throw new SesionPedidoInvalidaException(estado, mensaje);
        }
    }

    private async Task<PedidoDto> LeerPedidoConfirmadoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(cuerpo))
        {
            logger?.LogWarning("Respuesta HTTP {Status} vacía al registrar pedido; se mantiene envío en verificación.", (int)respuesta.StatusCode);
            throw new RespuestaPedidoInciertaException("Recibimos una respuesta vacía del servidor al registrar el pedido. Conservamos tu referencia para verificarlo sin duplicar.");
        }

        PedidoApiDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<PedidoApiDto>(cuerpo, JsonOpciones);
        }
        catch (JsonException ex)
        {
            logger?.LogWarning("Respuesta HTTP {Status} con JSON malformado al registrar pedido; se mantiene envío en verificación.", (int)respuesta.StatusCode);
            throw new RespuestaPedidoInciertaException("No pudimos interpretar la respuesta del servidor al registrar el pedido. Conservamos tu referencia para verificarlo sin duplicar.", ex);
        }

        var mapeado = dto is null ? null : MapearPedido(dto);
        if (mapeado is null)
        {
            logger?.LogWarning("Respuesta HTTP {Status} sin identificador de pedido válido; se mantiene envío en verificación.", (int)respuesta.StatusCode);
            throw new RespuestaPedidoInciertaException("La respuesta del servidor no incluyó un identificador de pedido válido. Conservamos tu referencia para verificarlo sin duplicar.");
        }

        return mapeado;
    }

    private async Task<PedidoDto> LeerPedidoAsync(HttpResponseMessage respuesta, Guid pedidoSolicitado, CancellationToken ct)
    {
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(cuerpo))
        {
            throw ConsultaInvalida("cuerpo vacío", pedidoSolicitado);
        }

        PedidoApiDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<PedidoApiDto>(cuerpo, JsonOpciones);
        }
        catch (JsonException)
        {
            // No se registra el cuerpo ni la excepción (podrían contener datos sensibles): solo el tipo de incidencia.
            throw ConsultaInvalida("JSON malformado", pedidoSolicitado);
        }
        catch (NotSupportedException)
        {
            throw ConsultaInvalida("contenido no interpretable", pedidoSolicitado);
        }

        if (dto is null)
        {
            throw ConsultaInvalida("null", pedidoSolicitado);
        }

        if (dto.Id is not { } id || id == Guid.Empty)
        {
            throw ConsultaInvalida("identificador ausente o vacío", pedidoSolicitado);
        }

        if (id != pedidoSolicitado)
        {
            // Nunca mostrar otro pedido ni asumir cambios de estado o pago a partir de él.
            throw ConsultaInvalida("identificador distinto del solicitado", pedidoSolicitado);
        }

        var mapeado = MapearPedido(dto);
        if (mapeado is null)
        {
            throw ConsultaInvalida("pedido incompleto", pedidoSolicitado);
        }

        return mapeado;
    }

    private ConsultaPedidoInvalidaException ConsultaInvalida(string incidencia, Guid pedidoSolicitado)
    {
        logger?.LogWarning(
            "Respuesta inválida al consultar un pedido individual ({Incidencia}, pedido #{PedidoCorto}); se conserva el último estado válido.",
            incidencia,
            ContextoMesa.Corto(pedidoSolicitado));
        return new ConsultaPedidoInvalidaException(EnvioPedidoState.MensajeConsultaInvalida);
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

    private PedidoDto? MapearPedido(PedidoApiDto p)
    {
        if (p.Id is not { } id || id == Guid.Empty)
        {
            RegistrarIncidencia("id", "(ausente)", Guid.Empty);
            return null;
        }

        var estado = ParsearEstadoPedido(p.Estado);
        var estadoPago = ParsearEstadoPago(p.EstadoPago);

        if (estado == EstadoPedido.Desconocido)
        {
            RegistrarIncidencia("estado", p.Estado, id);
        }

        if (estadoPago == EstadoPago.Desconocido)
        {
            RegistrarIncidencia("estadoPago", p.EstadoPago, id);
        }

        // Respuesta incompleta sin total o número válido: nunca asumir importe ni estado como confirmado.
        if (p.Total is not { } total || total < 0 || string.IsNullOrWhiteSpace(p.Numero))
        {
            RegistrarIncidencia("respuestaIncompleta", "numero_o_total_ausente", id);
            estado = EstadoPedido.Desconocido;
            estadoPago = EstadoPago.Desconocido;
            total = p.Total is >= 0 ? p.Total.Value : 0m;
        }

        return new PedidoDto(
            Id: id,
            Numero: string.IsNullOrWhiteSpace(p.Numero) ? $"#{ContextoMesa.Corto(id)}" : p.Numero,
            SucursalId: p.SucursalId ?? Guid.Empty,
            Sede: string.IsNullOrWhiteSpace(p.Sede) ? "Sede" : p.Sede,
            MesaNumero: p.MesaNumero ?? 0,
            RegistradoUtc: p.RegistradoUtc ?? DateTimeOffset.UtcNow,
            Moneda: string.IsNullOrWhiteSpace(p.Moneda) ? "PEN" : p.Moneda,
            Total: total,
            MedioPago: string.IsNullOrWhiteSpace(p.MedioPago) ? MediosPago.Caja : p.MedioPago,
            Estado: estado,
            EstadoPago: estadoPago,
            MotivoRechazo: string.IsNullOrWhiteSpace(p.MotivoRechazo) ? null : p.MotivoRechazo,
            Comentario: string.IsNullOrWhiteSpace(p.Comentario) ? null : p.Comentario,
            Lineas: (p.Lineas ?? []).Select(l => new LineaPedidoDto(
                l.ProductoId,
                string.IsNullOrWhiteSpace(l.Nombre) ? "Producto" : l.Nombre,
                l.Cantidad,
                l.PrecioUnitario,
                string.IsNullOrWhiteSpace(l.Observacion) ? null : l.Observacion)).ToList(),
            ModalidadCobro: p.ModalidadCobro,
            CobroNumero: p.CobroNumero,
            PagadoUtc: p.PagadoUtc);
    }

    private void RegistrarIncidencia(string campo, string? valor, Guid pedidoId)
    {
        logger?.LogWarning(
            "Incidencia en contrato de pedidos: campo {Campo} con valor no reconocido '{Valor}' (pedido #{PedidoCorto}).",
            campo,
            SanitizarParaLog(valor),
            ContextoMesa.Corto(pedidoId));
    }

    /// <summary>
    /// Sanitiza valores antes de registrar en log: trunca, quita saltos de línea y redacta cadenas que parezcan tokens/credenciales.
    /// </summary>
    public static string SanitizarParaLog(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            return "(vacio)";
        }

        var limpio = valor.Trim().Replace("\r", "").Replace("\n", "");
        if (limpio.Contains("Bearer", StringComparison.OrdinalIgnoreCase)
            || limpio.Contains("token", StringComparison.OrdinalIgnoreCase)
            || (limpio.Length >= 32 && limpio.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')))
        {
            return "[REDACTADO]";
        }

        return limpio.Length <= 32 ? limpio : limpio[..32] + "…";
    }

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
        _ => EstadoPedido.Desconocido,
    };

    public static EstadoPago ParsearEstadoPago(string? valor) => valor?.Trim().ToLowerInvariant() switch
    {
        "pagado" => EstadoPago.Pagado,
        "pendienteencaja" or "pendiente_en_caja" => EstadoPago.PendienteEnCaja,
        _ => EstadoPago.Desconocido,
    };

    private static string HuellaCorta(string valor)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor)))[..16];

    private static JsonSerializerOptions CrearOpciones() => new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record ConflictoApi(string? Codigo, long? VersionCarta, List<CambioApi>? Cambios);

    private sealed record CambioApi(Guid ProductoId, string? Nombre, decimal? PrecioNuevo, bool Disponible);

    private sealed record LineaPedidoApiDto(
        Guid ProductoId,
        string? Nombre,
        int Cantidad,
        decimal PrecioUnitario,
        string? Observacion,
        decimal Subtotal);

    private sealed record PedidoApiDto(
        Guid? Id,
        string? Numero,
        Guid? SucursalId,
        string? Sede,
        int? MesaNumero,
        DateTimeOffset? RegistradoUtc,
        string? Moneda,
        decimal? Total,
        string? MedioPago,
        string? Estado,
        string? EstadoPago,
        string? MotivoRechazo,
        string? Comentario,
        List<LineaPedidoApiDto>? Lineas,
        ModalidadPago? ModalidadCobro,
        string? CobroNumero,
        DateTimeOffset? PagadoUtc);
}
