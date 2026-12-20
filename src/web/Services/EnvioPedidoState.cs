using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Resultado de pulsar «Confirmar y enviar» o «Reintentar».</summary>
public enum EstadoConfirmacion
{
    /// <summary>El servidor registró el pedido (o lo devolvió al reintentar con la misma clave).</summary>
    Enviado,

    /// <summary>No se envió nada: ver <see cref="ResultadoConfirmacion.Motivo"/>. El carrito se conserva.</summary>
    Bloqueado,

    /// <summary>Respuesta incierta: se conserva la clave para reintentar sin duplicar. «Estamos verificando tu pedido».</summary>
    Verificando,

    /// <summary>La carta cambió (precio, agotado o versión). Nada se registró; el carrito se revalidó y se conserva.</summary>
    CartaCambiada,

    /// <summary>QR revocado, sesión vencida o atención cerrada según el servidor. Nada se registró; hay que volver a escanear.</summary>
    SesionInvalida,

    /// <summary>El servidor rechazó el contenido (reglas). Nada se registró; el carrito se conserva.</summary>
    Rechazado,

    /// <summary>Ya hay un envío en curso: se ignoró el clic repetido.</summary>
    EnCurso,

    /// <summary>
    /// No se envió porque el navegador no pudo conservar la clave de reintento (almacenamiento bloqueado o lleno). Enviar sin
    /// respaldo podría duplicar el pedido si se pierde la respuesta.
    /// </summary>
    SinRespaldo,
}

public sealed record ResultadoConfirmacion(
    EstadoConfirmacion Estado,
    MotivoBloqueo Motivo = MotivoBloqueo.Ninguno,
    PedidoDto? Pedido = null,
    IReadOnlyList<CambioProducto>? Cambios = null,
    string Mensaje = "");

public enum EstadoConsulta
{
    Encontrado,
    NoEncontrado,
    SinConexion,
    SesionInvalida,

    /// <summary>La consulta paginada se interrumpió antes de completarse: no se deben mostrar importes parciales como definitivos.</summary>
    Incompleto,

    /// <summary>
    /// El servidor respondió a la consulta individual, pero la respuesta no se pudo interpretar (vacía, JSON malformado,
    /// <c>null</c>, sin identificador o con un identificador distinto del solicitado). No se asume ningún cambio de estado ni pago.
    /// </summary>
    RespuestaInvalida,
}

public sealed record ResultadoConsultaPedido(
    EstadoConsulta Estado,
    PedidoDto? Pedido = null,
    EstadoSesionMesa? Sesion = null,
    string? Mensaje = null);

public sealed record ResultadoListaPedidos(
    EstadoConsulta Estado,
    IReadOnlyList<PedidoDto> Pedidos,
    EstadoSesionMesa? Sesion = null,
    string? Mensaje = null);

/// <summary>
/// Referencia mínima y NO sensible guardada en localStorage (con vencimiento) mientras un envío está en vuelo.
/// Si el cliente cierra la pestaña o navegador (perdiendo sessionStorage), al volver a escanear el mismo QR dentro de la
/// atención vigente se le avisa que revise «Mis pedidos» antes de volver a pedir, evitando duplicados sin guardar datos del carrito.
/// </summary>
public sealed record ReferenciaEnvioTrasCierre(
    string ClaveIdempotencia,
    string ClaveComensal,
    string Sede,
    string Salon,
    int MesaNumero,
    DateTimeOffset CreadoUtc,
    DateTimeOffset VenceUtc,
    string ClaveMesa = "");

/// <summary>Envío guardado ANTES de llamar al servidor. Se reutiliza tal cual al reintentar, incluso tras recargar.</summary>
public sealed record EnvioPendiente(
    string ClaveIdempotencia,
    ContextoMesa Contexto,
    SolicitudPedido Solicitud,
    DateTimeOffset CreadoUtc,
    int Intentos);

/// <summary>Referencia local a un pedido registrado (la verdad la tiene el servidor).</summary>
/// <param name="MesaClave">Clave de la atención (<see cref="ContextoMesa.Clave"/>).</param>
/// <param name="SesionComensalId">Comensal que lo envió. Null en referencias guardadas por la entrega 2.</param>
public sealed record PedidoPropio(Guid Id, string Numero, string MesaClave, DateTimeOffset RegistradoUtc, decimal Total,
    Guid? SesionComensalId = null);

/// <summary>
/// Envío y seguimiento de pedidos desde la web. Coordina la revisión final, la clave de reintento (Idempotency-Key), el envío
/// incierto y la lista «Mis pedidos». Todo se guarda en sessionStorage.
/// <list type="bullet">
/// <item>Antes de enviar: reglas de la entrega 1 (mesa vigente, carrito validado, restaurante disponible, sin agotados, pago en
/// caja), revalidación de la carta sin caché y precios cambiados aceptados por la persona.</item>
/// <item>La clave se guarda (y se verifica que quedó guardada) ANTES de enviar. Si no se puede guardar, NO se envía.</item>
/// <item>Si no hay respuesta, se conserva el envío: «Reintentar» manda la misma clave y el mismo contenido y el servidor devuelve
/// el pedido ya registrado en lugar de crear otro.</item>
/// <item>Revisión del PR #32: cada envío pendiente se guarda con su propia clave de almacenamiento, aislada por sede, salón, mesa,
/// atención y comensal. Si el cliente cambió de mesa, atención o comensal, el envío anterior se conserva pero NO se reintenta
/// automáticamente ni bloquea los pedidos de la atención nueva.</item>
/// <item>La referencia del envío pendiente se elimina solo después de guardar el resultado en «Mis pedidos».</item>
/// <item>Un solo envío a la vez: los clics repetidos se ignoran (<see cref="EstadoConfirmacion.EnCurso"/>).</item>
/// </list>
/// </summary>
public sealed class EnvioPedidoState(
    ISesionAlmacen almacen,
    IPedidoService pedidos,
    CarritoState carrito,
    MesaState mesa,
    RevalidacionCartaState carta,
    TimeProvider? reloj = null,
    IAlmacenLocal? almacenLocal = null,
    IMesaService? mesas = null)
{
    /// <summary>Clave del envío pendiente de la entrega 2 (una sola para todo el navegador). Se migra al leerla.</summary>
    public const string ClaveEnvio = "sisweb.envio-pendiente";

    /// <summary>Lista de claves de envíos pendientes (una por atención y comensal).</summary>
    public const string ClaveIndiceEnvios = "sisweb.envios-pendientes";

    public const string ClavePedidos = "sisweb.mis-pedidos";

    /// <summary>Referencias mínimas en localStorage para avisar tras un cierre de pestaña durante un envío incierto.</summary>
    public const string ClaveReferenciasLocal = "sisweb.recuperacion.envios";

    /// <summary>Frecuencia del seguimiento con la pantalla activa.</summary>
    public static readonly TimeSpan IntervaloSeguimiento = TimeSpan.FromSeconds(10);

    public const string MensajeVerificando =
        "Estamos verificando tu pedido. No hace falta que vuelvas a pedir: conservamos tu pedido y lo reintentamos con la misma referencia.";

    public const string MensajeSinRespaldo =
        "No pudimos guardar la referencia de tu pedido en este navegador (almacenamiento bloqueado, modo privado o sin espacio). " +
        "Para no arriesgarnos a duplicarlo, no lo enviamos. Tu carrito se conserva: habilita el almacenamiento del sitio o pide ayuda al personal.";

    /// <summary>Mensaje recuperable cuando la consulta individual de un pedido devuelve una respuesta inválida.</summary>
    public const string MensajeConsultaInvalida =
        "No pudimos actualizar tu pedido. Vuelve a consultar en un momento.";

    /// <summary>Aviso para un envío incierto propio: caja todavía no puede buscar por la referencia de envío.</summary>
    public const string MensajeEnvioInciertoPropio =
        "No pudimos confirmar si tu pedido llegó. Antes de volver a pedir, consulta con caja para evitar duplicados.";

    /// <summary>
    /// Aviso genérico cuando hay envíos sin respuesta en este dispositivo cuya pertenencia al comensal actual no se puede
    /// verificar. No incluye sede, salón, mesa, hora ni referencias: compartir una pestaña o dispositivo no acredita identidad.
    /// </summary>
    public const string MensajeAvisoGenericoEnviosPrevios =
        "En este dispositivo quedó un envío sin confirmar de una sesión anterior. Si no reconoces haberlo hecho, no es tuyo. " +
        "Si crees que tu pedido no llegó, consulta con caja antes de volver a pedir para evitar duplicados.";

    public const string MensajeOtraAtencion =
        "Ese envío es de otra mesa, atención o comensal: no se reintenta automáticamente para no mezclarlo con tu atención actual.";

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private readonly List<PedidoPropio> _misPedidos = [];
    private readonly Dictionary<string, EnvioPendiente> _pendientes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ReferenciaEnvioTrasCierre> _referenciasLocal = new(StringComparer.Ordinal);
    private bool _iniciado;
    private bool _lecturaFallida;

    /// <summary>Comensales (ClaveComensal) que ocultaron el aviso genérico en esta sesión. No toca los pendientes.</summary>
    private readonly HashSet<string> _avisosGenericosOcultos = new(StringComparer.Ordinal);

    /// <summary>Clave de almacenamiento del envío pendiente de un comensal en una atención.</summary>
    public static string ClaveEnvioDe(ContextoMesa contexto) => $"{ClaveEnvio}:{contexto.ClaveComensal}";

    /// <summary>Identifica a esta persona en la atención (lo emite el servidor al validar el QR; ver <see cref="ContextoMesa"/>).</summary>
    public Guid SesionComensalId => mesa.Contexto?.SesionComensalId ?? Guid.Empty;

    /// <summary>Envío sin respuesta de la atención y comensal ACTUALES. Null si no hay nada por verificar aquí.</summary>
    public EnvioPendiente? Pendiente => mesa.Contexto is { } c && _pendientes.TryGetValue(c.ClaveComensal, out var p) ? p : null;

    /// <summary>Envíos sin respuesta de otra mesa, atención o comensal: se conservan, pero no se reintentan solos.</summary>
    /// <summary>
    /// Referencia de un envío incierto cuya pestaña se cerró antes de confirmar el resultado (sessionStorage se perdió, pero
    /// localStorage conservó solo el código corto y la mesa). Permite avisar sin reenviar a ciegas ni duplicar.
    /// </summary>
    /// <summary>
    /// Aviso de envío incierto tras cierre de pestaña. Solo coincide si la referencia vigente pertenece exactamente a la
    /// misma mesa, atención y comensal (<see cref="ContextoMesa.ClaveComensal"/>); nunca atribuye un envío solo por mesa.
    /// </summary>
    public ReferenciaEnvioTrasCierre? AvisoTrasCierre
        => mesa.Contexto is { TieneSesion: true } actual
           && !_pendientes.ContainsKey(actual.ClaveComensal)
           && _referenciasLocal.TryGetValue(actual.ClaveComensal, out var propia)
           && propia.VenceUtc > _reloj.GetUtcNow()
            ? propia
            : null;

    /// <summary>
    /// Envíos sin respuesta guardados en esta pestaña que NO pertenecen al comensal actual (otra mesa, otra atención o
    /// otro comensal). Compartir pestaña o dispositivo no acredita identidad, así que la interfaz nunca muestra estos
    /// envíos con sus datos: solo usa <see cref="MostrarAvisoGenericoEnviosPrevios"/>. Se conserva para diagnóstico y pruebas.
    /// </summary>
    public IReadOnlyList<EnvioPendiente> PendientesDeOtrasAtenciones
        => _pendientes
            .Where(p => p.Key != mesa.Contexto?.ClaveComensal
                        && !(mesa.Contexto is { SesionMesaId: { } actualMesa }
                             && p.Value.Contexto.SesionMesaId == actualMesa
                             && p.Value.Contexto.SesionComensalId != mesa.Contexto.SesionComensalId))
            .Select(p => p.Value)
            .OrderBy(p => p.CreadoUtc)
            .ToList();

    /// <summary>
    /// True si hay envíos sin respuesta en este dispositivo que no se pueden atribuir al comensal actual y el comensal
    /// actual no ocultó el aviso genérico. La vista solo muestra <see cref="MensajeAvisoGenericoEnviosPrevios"/>.
    /// </summary>
    public bool MostrarAvisoGenericoEnviosPrevios
        => mesa.Contexto is { TieneSesion: true } actual
           && !_avisosGenericosOcultos.Contains(actual.ClaveComensal)
           && _pendientes.Keys.Any(k => k != actual.ClaveComensal);

    /// <summary>
    /// Oculta el aviso genérico SOLO para el comensal actual (en esta sesión de la pestaña). Nunca borra ni modifica
    /// envíos pendientes, propios ni ajenos, y nunca ejecuta un POST.
    /// </summary>
    public bool OcultarAvisoGenericoEnviosPrevios()
    {
        if (mesa.Contexto is not { TieneSesion: true } actual)
        {
            return false;
        }

        var agregado = _avisosGenericosOcultos.Add(actual.ClaveComensal);
        if (agregado)
        {
            OnChange?.Invoke();
        }

        return true;
    }

    /// <summary>True si el navegador no deja leer o escribir los datos del envío (se informa al cliente).</summary>
    public bool AlmacenNoDisponible { get; private set; }

    public bool Enviando { get; private set; }

    public IReadOnlyList<PedidoPropio> MisPedidos => _misPedidos;

    public event Action? OnChange;

    /// <summary>Pedidos propios de esa atención (y del comensal actual). Nunca los de una atención anterior.</summary>
    public IReadOnlyList<PedidoPropio> PedidosDe(string mesaClave)
        => _misPedidos.Where(p => p.MesaClave == mesaClave && (p.SesionComensalId is null || p.SesionComensalId == SesionComensalId))
            .OrderByDescending(p => p.RegistradoUtc).ToList();

    public async Task InicializarAsync()
    {
        if (_iniciado)
        {
            return;
        }

        _iniciado = true;
        var (okIndice, indice) = await almacen.IntentarLeerAsync(ClaveIndiceEnvios);
        _lecturaFallida = !okIndice;
        foreach (var clave in Deserializar<List<string>>(indice) ?? [])
        {
            var (ok, json) = await almacen.IntentarLeerAsync(clave);
            _lecturaFallida |= !ok;
            if (Deserializar<EnvioPendiente>(json) is { } envio)
            {
                _pendientes[envio.Contexto.ClaveComensal] = envio;
            }
        }

        // Migración: envío pendiente guardado por la entrega 2 con la clave única.
        var (okAnterior, anterior) = await almacen.IntentarLeerAsync(ClaveEnvio);
        _lecturaFallida |= !okAnterior;
        if (Deserializar<EnvioPendiente>(anterior) is { } migrado && !_pendientes.ContainsKey(migrado.Contexto.ClaveComensal))
        {
            _pendientes[migrado.Contexto.ClaveComensal] = migrado;
            if (await PersistirPendienteAsync(migrado))
            {
                await almacen.IntentarEliminarAsync(ClaveEnvio);
            }
        }

        var (okPedidos, lista) = await almacen.IntentarLeerAsync(ClavePedidos);
        _lecturaFallida |= !okPedidos;
        if (Deserializar<List<PedidoPropio>>(lista) is { } guardados)
        {
            _misPedidos.AddRange(guardados);
        }

        await CargarReferenciasLocalAsync();
        AlmacenNoDisponible = _lecturaFallida;
        OnChange?.Invoke();
    }

    /// <summary>
    /// Oculta el aviso de un envío previo tras cierre de pestaña cuando el cliente ya verificó «Mis pedidos» o con caja.
    /// Elimina únicamente la referencia del comensal actual (misma mesa, atención y comensal), sin afectar a otros comensales.
    /// </summary>
    public async Task DescartarAvisoTrasCierreAsync()
    {
        if (mesa.Contexto is not { TieneSesion: true } actual)
        {
            return;
        }

        if (await EliminarReferenciaLocalAsync(actual.ClaveComensal))
        {
            OnChange?.Invoke();
        }
    }

    /// <summary>Limpia referencias locales de una mesa cuando caja cierra la atención, para que la nueva atención no herede avisos.</summary>
    public async Task LimpiarReferenciasDeMesaAsync(string claveMesa)
    {
        await InicializarAsync();
        var vigentes = await LeerReferenciasLocalVigentesAsync();
        var quitado = false;
        foreach (var clave in vigentes.Where(kv => kv.Value.ClaveMesa == claveMesa || kv.Key.StartsWith(claveMesa + ":", StringComparison.Ordinal)).Select(kv => kv.Key).ToList())
        {
            quitado |= vigentes.Remove(clave);
        }

        foreach (var clave in _referenciasLocal.Where(kv => kv.Value.ClaveMesa == claveMesa || kv.Key.StartsWith(claveMesa + ":", StringComparison.Ordinal)).Select(kv => kv.Key).ToList())
        {
            quitado |= _referenciasLocal.Remove(clave);
        }

        if (quitado)
        {
            SincronizarReferenciasMemoria(vigentes);
            await EscribirReferenciasLocalAsync(vigentes);
            OnChange?.Invoke();
        }
    }

    /// <summary>Reglas de la revisión final: las de la entrega 1 más envío por verificar y precios cambiados.</summary>
    public MotivoBloqueo Evaluar() => ReglasConfirmacion.EvaluarEnvio(carrito, mesa, carta, this);

    /// <summary>Revisión final → servidor. Nunca envía si hay un bloqueo; el carrito solo se vacía si se registró.</summary>
    public async Task<ResultadoConfirmacion> ConfirmarAsync(CancellationToken ct = default)
    {
        // El candado se toma ANTES de cualquier espera: un doble clic no puede crear dos envíos.
        if (Enviando)
        {
            return new ResultadoConfirmacion(EstadoConfirmacion.EnCurso);
        }

        Enviando = true;
        OnChange?.Invoke();
        try
        {
            await InicializarAsync();
            if (Pendiente is not null)
            {
                return new ResultadoConfirmacion(EstadoConfirmacion.Verificando, MotivoBloqueo.EnvioEnVerificacion, Mensaje: MensajeVerificando);
            }

            if (mesa.Contexto is not { } contexto || !contexto.TieneSesion)
            {
                // Sin mesa, o contexto guardado por la entrega 1 (sin sesión de mesa o comensal): hay que volver a escanear.
                return Bloqueado(MotivoBloqueo.SinMesa);
            }

            // Lo que depende de la carta (revisión pendiente, sin conexión, restaurante, agotados) se decide después de
            // revalidarla aquí mismo; lo demás (sesión, carrito vacío o pendiente, pago) bloquea desde ya.
            var motivo = ReglasConfirmacion.Evaluar(carrito, mesa, carta);
            if (!DependeDeLaCarta(motivo))
            {
                return Bloqueado(motivo);
            }

            // Revalidación de precios y disponibilidad justo antes de enviar (sin caché).
            await carta.RevalidarAntesDeEnviarAsync(contexto.SucursalId, ct);
            if (mesa.Contexto?.ClaveComensal != contexto.ClaveComensal)
            {
                return Bloqueado(MotivoBloqueo.ContextoCambiado);
            }

            motivo = Evaluar();
            if (motivo != MotivoBloqueo.Ninguno)
            {
                return Bloqueado(motivo);
            }

            if (_lecturaFallida)
            {
                // No se pudo leer si había un envío sin respuesta: enviar podría duplicarlo.
                AlmacenNoDisponible = true;
                return SinRespaldo();
            }

            var solicitud = new SolicitudPedido(
                SesionMesaId: contexto.SesionMesaId!.Value,
                SesionComensalId: contexto.SesionComensalId!.Value,
                VersionCarta: carta.Carta!.Version,
                MedioPago: carrito.MedioPago,
                Comentario: carrito.Comentario,
                Lineas: carrito.LineasParaEnviar());

            // La clave se guarda ANTES de enviar y se comprueba que quedó guardada. Si no, no se envía.
            var envio = new EnvioPendiente(Guid.NewGuid().ToString("D"), contexto, solicitud, _reloj.GetUtcNow(), 0);
            if (!await PersistirPendienteAsync(envio))
            {
                AlmacenNoDisponible = true;
                await almacen.IntentarEliminarAsync(ClaveEnvioDe(contexto));
                return SinRespaldo();
            }

            _pendientes[contexto.ClaveComensal] = envio;
            return await EnviarPendienteAsync(envio, ct);
        }
        finally
        {
            Enviando = false;
            OnChange?.Invoke();
        }
    }

    /// <summary>
    /// Reintenta un envío incierto con la misma clave y el mismo contenido.
    /// </summary>
    /// <param name="automatico">True cuando lo dispara la app (por ejemplo, al recargar).</param>
    /// <param name="claveComensal">Clave opcional; tanto en reintentos manuales como automáticos solo se permite reenviar
    /// si coincide exactamente con la mesa, atención y comensal actuales (nunca ejecuta POST para otra atención).</param>
    /// <param name="ct">Cancelación.</param>
    public async Task<ResultadoConfirmacion> ReintentarAsync(bool automatico = false, string? claveComensal = null, CancellationToken ct = default)
    {
        _ = automatico;
        if (Enviando)
        {
            return new ResultadoConfirmacion(EstadoConfirmacion.EnCurso);
        }

        Enviando = true;
        OnChange?.Invoke();
        try
        {
            await InicializarAsync();
            var envio = claveComensal is null ? Pendiente : _pendientes.GetValueOrDefault(claveComensal);
            if (envio is null)
            {
                return Bloqueado(MotivoBloqueo.Ninguno);
            }

            if (mesa.Contexto is not { TieneSesion: true } actual
                || envio.Contexto.ClaveComensal != actual.ClaveComensal
                || envio.Contexto.SucursalId != actual.SucursalId
                || envio.Contexto.MesaId != actual.MesaId
                || envio.Solicitud.SesionMesaId != actual.SesionMesaId
                || envio.Solicitud.SesionComensalId != actual.SesionComensalId)
            {
                return new ResultadoConfirmacion(EstadoConfirmacion.Bloqueado, MotivoBloqueo.ContextoCambiado, Mensaje: MensajeOtraAtencion);
            }

            return await EnviarPendienteAsync(envio, ct);
        }
        finally
        {
            Enviando = false;
            OnChange?.Invoke();
        }
    }

    /// <summary>
    /// Antes descartaba el envío pendiente de otra mesa o atención. Tercera revisión del PR #39: un envío de otra mesa,
    /// atención o comensal no se puede atribuir al comensal actual (compartir pestaña o dispositivo no acredita identidad),
    /// así que NUNCA se borra desde aquí. Solo oculta el aviso genérico para el comensal actual, sin tocar pendientes
    /// ajenos ni ejecutar POST. Devuelve siempre false: ningún pendiente se descarta.
    /// </summary>
    public async Task<bool> DescartarPendienteDeOtraAtencionAsync(string claveComensal)
    {
        await InicializarAsync();
        _ = claveComensal;
        // Solo se oculta el aviso en la vista del comensal actual; el pendiente (propio o ajeno) se conserva intacto.
        OcultarAvisoGenericoEnviosPrevios();
        return false;
    }

    /// <summary>Consulta un pedido propio. Sin conexión no borra nada: la pantalla conserva el último estado.</summary>
    public async Task<ResultadoConsultaPedido> ConsultarAsync(Guid pedidoId, CancellationToken ct = default)
    {
        await InicializarAsync();
        if (mesa.Contexto is not { TieneSesion: true } contexto)
        {
            return mesa.UltimaInvalidacion is { } motivo
                ? new ResultadoConsultaPedido(EstadoConsulta.SesionInvalida, Sesion: motivo, Mensaje: mesa.MensajeInvalidacion)
                : new ResultadoConsultaPedido(EstadoConsulta.NoEncontrado);
        }

        try
        {
            var pedido = await pedidos.ConsultarAsync(contexto, contexto.SesionComensalId!.Value, pedidoId, ct);
            return pedido is null
                ? new ResultadoConsultaPedido(EstadoConsulta.NoEncontrado)
                : new ResultadoConsultaPedido(EstadoConsulta.Encontrado, pedido);
        }
        catch (SesionPedidoInvalidaException ex)
        {
            await InvalidarSesionPorServidorAsync(contexto, ex.Estado, ex.Message);
            return new ResultadoConsultaPedido(EstadoConsulta.SesionInvalida, Sesion: ex.Estado, Mensaje: ex.Message);
        }
        catch (ConsultaPedidoInvalidaException ex)
        {
            return new ResultadoConsultaPedido(EstadoConsulta.RespuestaInvalida, Mensaje: ex.Message);
        }
        catch (Exception ex) when (EsFalloDeRed(ex, ct))
        {
            return new ResultadoConsultaPedido(EstadoConsulta.SinConexion);
        }
    }

    /// <summary>Pedidos propios de la atención actual con su estado y pago, según el servidor.</summary>
    public async Task<ResultadoListaPedidos> ListarAsync(CancellationToken ct = default)
    {
        await InicializarAsync();
        if (mesa.Contexto is not { TieneSesion: true } contexto)
        {
            return mesa.UltimaInvalidacion is { } motivo
                ? new ResultadoListaPedidos(EstadoConsulta.SesionInvalida, [], Sesion: motivo, Mensaje: mesa.MensajeInvalidacion)
                : new ResultadoListaPedidos(EstadoConsulta.NoEncontrado, []);
        }

        try
        {
            var lista = await pedidos.ListarPropiosAsync(contexto, contexto.SesionComensalId!.Value, ct);
            return new ResultadoListaPedidos(lista.Count == 0 ? EstadoConsulta.NoEncontrado : EstadoConsulta.Encontrado, lista);
        }
        catch (SesionPedidoInvalidaException ex)
        {
            await InvalidarSesionPorServidorAsync(contexto, ex.Estado, ex.Message);
            return new ResultadoListaPedidos(EstadoConsulta.SesionInvalida, [], Sesion: ex.Estado, Mensaje: ex.Message);
        }
        catch (ListadoPedidosIncompletoException ex)
        {
            return new ResultadoListaPedidos(EstadoConsulta.Incompleto, [], Mensaje: ex.Message);
        }
        catch (Exception ex) when (EsFalloDeRed(ex, ct))
        {
            return new ResultadoListaPedidos(EstadoConsulta.SinConexion, []);
        }
    }

    /// <summary>
    /// Invalida inmediatamente la sesión rechazada por el servidor en adaptador, memoria y sessionStorage, limpiando
    /// el historial visible de esa sesión pero conservando la protección de envíos inciertos (sin reenvíos automáticos).
    /// </summary>
    public async Task InvalidarSesionPorServidorAsync(ContextoMesa contexto, EstadoSesionMesa motivo, string mensaje)
    {
        mesas?.InvalidarSesion(contexto);
        var quitados = _misPedidos.RemoveAll(p => p.MesaClave == contexto.Clave
            && (p.SesionComensalId is null || p.SesionComensalId == contexto.SesionComensalId));
        if (quitados > 0)
        {
            await almacen.IntentarGuardarAsync(ClavePedidos, JsonSerializer.Serialize(_misPedidos));
        }

        if (mesa.Contexto?.ClaveComensal == contexto.ClaveComensal)
        {
            await mesa.InvalidarSesionActualAsync(motivo, mensaje, contexto.Token);
        }

        OnChange?.Invoke();
    }

    /// <summary>Elimina del caché local los pedidos pertenecientes a atenciones anteriores para que una nueva atención nunca herede datos previos.</summary>
    public async Task LimpiarHistorialDeOtrasAtencionesAsync(ContextoMesa nuevoContexto)
    {
        await InicializarAsync();
        var quitados = _misPedidos.RemoveAll(p => p.MesaClave != nuevoContexto.Clave);
        if (quitados > 0)
        {
            await almacen.IntentarGuardarAsync(ClavePedidos, JsonSerializer.Serialize(_misPedidos));
            OnChange?.Invoke();
        }
    }

    /// <summary>
    /// «Volver a pedir» y «Editar una copia del carrito»: crea un carrito NUEVO con las líneas del pedido y la carta
    /// vigente. Nunca envía. Devuelve null si el carrito actual no está vacío, no hay mesa de esa sede o no se pudo
    /// revalidar la carta (sin conexión).
    /// </summary>
    public async Task<ResultadoCopia?> CopiarAlCarritoAsync(PedidoDto pedido, CancellationToken ct = default)
    {
        if (mesa.Contexto is not { } contexto || contexto.SucursalId != pedido.SucursalId || !carrito.Vacio
            || carrito.PendienteDeValidar(contexto.Clave))
        {
            return null;
        }

        if (!await carta.RevalidarAsync(contexto.SucursalId, ct) || carta.Carta is not { } vigente)
        {
            return null;
        }

        return carrito.CopiarLineas(pedido.Lineas, vigente);
    }

    private async Task<ResultadoConfirmacion> EnviarPendienteAsync(EnvioPendiente envio, CancellationToken ct)
    {
        var clave = envio.Contexto.ClaveComensal;
        ResultadoEnvioPedido respuesta;
        try
        {
            respuesta = await pedidos.EnviarAsync(envio.Contexto, envio.Solicitud, envio.ClaveIdempotencia, ct);
        }
        catch (Exception ex) when (EsFalloDeRed(ex, ct))
        {
            // Incierto: el pedido pudo registrarse. Se conserva la MISMA clave y el carrito.
            var actualizado = envio with { Intentos = envio.Intentos + 1 };
            _pendientes[clave] = actualizado;
            var guardado = await PersistirPendienteAsync(actualizado);
            AlmacenNoDisponible |= !guardado;
            return new ResultadoConfirmacion(EstadoConfirmacion.Verificando, MotivoBloqueo.EnvioEnVerificacion,
                Mensaje: guardado
                    ? MensajeVerificando
                    : MensajeVerificando + " No pudimos actualizar el respaldo en este navegador: no cierres esta pestaña hasta confirmarlo.");
        }

        // Hubo respuesta: el envío ya no es incierto.
        switch (respuesta.Estado)
        {
            case EstadoEnvio.Registrado when respuesta.Pedido is { } pedido:
            {
                // Primero se guarda el resultado; solo entonces se elimina la referencia del envío pendiente.
                var resultadoGuardado = await RegistrarPropioAsync(pedido, envio);
                _pendientes.Remove(clave);
                if (resultadoGuardado)
                {
                    await EliminarPendienteAsync(envio);
                }
                else
                {
                    // La referencia queda guardada: al recargar se vuelve a verificar con la misma clave (no duplica).
                    AlmacenNoDisponible = true;
                }

                // Solo se vacía si el carrito sigue siendo exactamente lo que se envió (pudo editarse mientras se verificaba).
                if (carrito.MesaClave == envio.Contexto.Clave
                    && carrito.LineasParaEnviar().SequenceEqual(envio.Solicitud.Lineas)
                    && carrito.Comentario == envio.Solicitud.Comentario)
                {
                    carrito.VaciarTrasEnvio();
                }

                var mensaje = respuesta.Repetido ? "Tu pedido ya estaba registrado: no se duplicó." : "Pedido registrado.";
                return new ResultadoConfirmacion(EstadoConfirmacion.Enviado, Pedido: pedido,
                    Mensaje: resultadoGuardado ? mensaje : mensaje + " No pudimos guardarlo en «Mis pedidos» de este navegador; consulta su estado ahora.");
            }

            case EstadoEnvio.CartaCambiada:
                await DescartarPendienteAsync(envio);

                // Se revalida para marcar precios anteriores/nuevos y agotados. El carrito se conserva.
                await carta.RevalidarAntesDeEnviarAsync(envio.Contexto.SucursalId, ct);
                return new ResultadoConfirmacion(EstadoConfirmacion.CartaCambiada, Evaluar(), Cambios: respuesta.Cambios,
                    Mensaje: respuesta.Mensaje ?? "La carta cambió. Revisa tu pedido y vuelve a confirmar.");

            case EstadoEnvio.SesionInvalida:
            case EstadoEnvio.NoAutorizado:
            {
                await DescartarPendienteAsync(envio);
                var motivoSesion = respuesta.Sesion ?? EstadoSesionMesa.Vencida;
                var mensajeSesion = respuesta.Mensaje ?? MensajesQr.Sesion(motivoSesion);
                await InvalidarSesionPorServidorAsync(envio.Contexto, motivoSesion, mensajeSesion);
                return new ResultadoConfirmacion(EstadoConfirmacion.SesionInvalida, MotivoBloqueo.SesionVencida,
                    Mensaje: mensajeSesion);
            }

            case EstadoEnvio.ErrorAlmacenamiento:
            {
                // El servidor simulado no pudo persistir el pedido (revirtió su memoria). Conservamos la misma clave para reintentar sin duplicar.
                var actualizado = envio with { Intentos = envio.Intentos + 1 };
                _pendientes[clave] = actualizado;
                var guardado = await PersistirPendienteAsync(actualizado);
                AlmacenNoDisponible |= !guardado;
                return new ResultadoConfirmacion(EstadoConfirmacion.Verificando, MotivoBloqueo.EnvioEnVerificacion,
                    Mensaje: respuesta.Mensaje ?? "No pudimos guardar tu pedido. Puedes reintentar con la misma referencia sin duplicar.");
            }

            case EstadoEnvio.ConflictoIdempotencia:
                await DescartarPendienteAsync(envio);
                return new ResultadoConfirmacion(EstadoConfirmacion.Rechazado,
                    Mensaje: respuesta.Mensaje ?? "Esa referencia ya corresponde a otro envío. Consulta «Mis pedidos» o verifica con caja antes de generar otra operación.");

            case EstadoEnvio.RestauranteNoDisponible:
                await DescartarPendienteAsync(envio);
                await carta.RevalidarAsync(envio.Contexto.SucursalId, ct);
                return new ResultadoConfirmacion(EstadoConfirmacion.Bloqueado, MotivoBloqueo.RestauranteNoDisponible,
                    Mensaje: ReglasConfirmacion.Mensaje(MotivoBloqueo.RestauranteNoDisponible));

            default:
                await DescartarPendienteAsync(envio);
                return new ResultadoConfirmacion(EstadoConfirmacion.Rechazado,
                    Mensaje: respuesta.Mensaje ?? "No se pudo registrar el pedido. Revisa tu carrito.");
        }
    }

    /// <summary>Respuesta definitiva sin pedido registrado: el envío deja de estar pendiente.</summary>
    private async Task DescartarPendienteAsync(EnvioPendiente envio)
    {
        _pendientes.Remove(envio.Contexto.ClaveComensal);
        await EliminarPendienteAsync(envio);
    }

    private async Task<bool> RegistrarPropioAsync(PedidoDto pedido, EnvioPendiente envio)
    {
        if (_misPedidos.All(p => p.Id != pedido.Id))
        {
            _misPedidos.Add(new PedidoPropio(pedido.Id, pedido.Numero, envio.Contexto.Clave, pedido.RegistradoUtc, pedido.Total,
                envio.Solicitud.SesionComensalId));
        }

        return await almacen.GuardarVerificadoAsync(ClavePedidos, JsonSerializer.Serialize(_misPedidos));
    }

    /// <summary>Guarda el envío con su propia clave y lo agrega al índice. True solo si ambos quedaron guardados.</summary>
    private async Task<bool> PersistirPendienteAsync(EnvioPendiente envio)
    {
        var clave = ClaveEnvioDe(envio.Contexto);
        if (!await almacen.GuardarVerificadoAsync(clave, JsonSerializer.Serialize(envio)))
        {
            return false;
        }

        var indice = ClavesIndice();
        if (!indice.Contains(clave))
        {
            indice.Add(clave);
        }

        var guardado = await almacen.GuardarVerificadoAsync(ClaveIndiceEnvios, JsonSerializer.Serialize(indice));
        if (guardado && almacenLocal is not null)
        {
            await GuardarReferenciaLocalAsync(new ReferenciaEnvioTrasCierre(
                envio.ClaveIdempotencia,
                envio.Contexto.ClaveComensal,
                envio.Contexto.Sede,
                envio.Contexto.Salon,
                envio.Contexto.Numero,
                envio.CreadoUtc,
                envio.Contexto.VenceUtc,
                envio.Contexto.ClaveMesa));
        }

        return guardado;
    }

    private async Task EliminarPendienteAsync(EnvioPendiente envio)
    {
        var ok = await almacen.IntentarEliminarAsync(ClaveEnvioDe(envio.Contexto));
        ok &= await almacen.IntentarGuardarAsync(ClaveIndiceEnvios, JsonSerializer.Serialize(ClavesIndice()));
        await EliminarReferenciaLocalAsync(envio.Contexto.ClaveComensal);

        AlmacenNoDisponible |= !ok;
    }

    private async Task CargarReferenciasLocalAsync()
    {
        if (almacenLocal is null)
        {
            return;
        }

        var (ok, json) = await almacenLocal.IntentarLeerAsync(ClaveReferenciasLocal);
        if (!ok || string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        var ahora = _reloj.GetUtcNow();
        var lista = Deserializar<List<ReferenciaEnvioTrasCierre>>(json);
        if (lista is null)
        {
            await almacenLocal.IntentarEliminarAsync(ClaveReferenciasLocal);
            return;
        }

        var purgada = false;
        foreach (var r in lista)
        {
            if (r.VenceUtc > ahora)
            {
                _referenciasLocal[r.ClaveComensal] = r;
            }
            else
            {
                purgada = true;
            }
        }

        if (purgada)
        {
            await GuardarReferenciasLocalAsync();
        }
    }

    private async Task<Dictionary<string, ReferenciaEnvioTrasCierre>> LeerReferenciasLocalVigentesAsync()
    {
        var vigentes = new Dictionary<string, ReferenciaEnvioTrasCierre>(StringComparer.Ordinal);
        if (almacenLocal is null)
        {
            return vigentes;
        }

        var (ok, json) = await almacenLocal.IntentarLeerAsync(ClaveReferenciasLocal);
        if (!ok || string.IsNullOrWhiteSpace(json))
        {
            return vigentes;
        }

        var ahora = _reloj.GetUtcNow();
        foreach (var r in Deserializar<List<ReferenciaEnvioTrasCierre>>(json) ?? [])
        {
            if (r.VenceUtc > ahora)
            {
                vigentes[r.ClaveComensal] = r;
            }
        }

        return vigentes;
    }

    private async Task GuardarReferenciaLocalAsync(ReferenciaEnvioTrasCierre referencia)
    {
        var vigentes = await LeerReferenciasLocalVigentesAsync();
        vigentes[referencia.ClaveComensal] = referencia;
        SincronizarReferenciasMemoria(vigentes);
        await EscribirReferenciasLocalAsync(vigentes);
    }

    private async Task<bool> EliminarReferenciaLocalAsync(string claveComensal)
    {
        var vigentes = await LeerReferenciasLocalVigentesAsync();
        var quitado = vigentes.Remove(claveComensal);
        quitado |= _referenciasLocal.Remove(claveComensal);
        if (quitado)
        {
            SincronizarReferenciasMemoria(vigentes);
            await EscribirReferenciasLocalAsync(vigentes);
        }

        return quitado;
    }

    private void SincronizarReferenciasMemoria(Dictionary<string, ReferenciaEnvioTrasCierre> vigentes)
    {
        _referenciasLocal.Clear();
        foreach (var (clave, valor) in vigentes)
        {
            _referenciasLocal[clave] = valor;
        }
    }

    private Task EscribirReferenciasLocalAsync(Dictionary<string, ReferenciaEnvioTrasCierre> vigentes)
        => almacenLocal is null
            ? Task.CompletedTask
            : vigentes.Count == 0
                ? almacenLocal.IntentarEliminarAsync(ClaveReferenciasLocal)
                : almacenLocal.IntentarGuardarAsync(ClaveReferenciasLocal, JsonSerializer.Serialize(vigentes.Values.ToList()));

    private Task GuardarReferenciasLocalAsync() => EscribirReferenciasLocalAsync(_referenciasLocal);

    private List<string> ClavesIndice() => _pendientes.Values.Select(p => ClaveEnvioDe(p.Contexto)).Distinct().ToList();

    private static T? Deserializar<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool DependeDeLaCarta(MotivoBloqueo motivo) => motivo is MotivoBloqueo.Ninguno
        or MotivoBloqueo.CartaSinRevalidar or MotivoBloqueo.SinConexion
        or MotivoBloqueo.RestauranteNoDisponible or MotivoBloqueo.ProductosNoDisponibles;

    private static ResultadoConfirmacion Bloqueado(MotivoBloqueo motivo)
        => new(EstadoConfirmacion.Bloqueado, motivo, Mensaje: ReglasConfirmacion.Mensaje(motivo));

    private static ResultadoConfirmacion SinRespaldo()
        => new(EstadoConfirmacion.SinRespaldo, MotivoBloqueo.AlmacenNoDisponible, Mensaje: MensajeSinRespaldo);

    private static bool EsFalloDeRed(Exception ex, CancellationToken ct)
        => ex is HttpRequestException or RespuestaPedidoInciertaException || (ex is TaskCanceledException && !ct.IsCancellationRequested);
}
