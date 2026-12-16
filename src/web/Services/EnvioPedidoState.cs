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

    /// <summary>QR revocado o sesión vencida según el servidor. Nada se registró; hay que volver a escanear.</summary>
    SesionInvalida,

    /// <summary>El servidor rechazó el contenido (reglas). Nada se registró; el carrito se conserva.</summary>
    Rechazado,

    /// <summary>Ya hay un envío en curso: se ignoró el clic repetido.</summary>
    EnCurso,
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
}

public sealed record ResultadoConsultaPedido(EstadoConsulta Estado, PedidoDto? Pedido = null);

/// <summary>Envío guardado ANTES de llamar al servidor. Se reutiliza tal cual al reintentar, incluso tras recargar.</summary>
public sealed record EnvioPendiente(
    string ClaveIdempotencia,
    ContextoMesa Contexto,
    SolicitudPedido Solicitud,
    DateTimeOffset CreadoUtc,
    int Intentos);

/// <summary>Referencia local a un pedido registrado (la verdad la tiene el servidor).</summary>
public sealed record PedidoPropio(Guid Id, string Numero, string MesaClave, DateTimeOffset RegistradoUtc, decimal Total);

/// <summary>
/// Envío y seguimiento de pedidos desde la web (entrega 2). Coordina la revisión final, la clave de reintento
/// (Idempotency-Key), el envío incierto y la lista «Mis pedidos». Todo se guarda en sessionStorage.
/// <list type="bullet">
/// <item>Antes de enviar: reglas de la entrega 1 (mesa vigente, carrito validado, restaurante disponible, sin agotados,
/// pago en caja), revalidación de la carta sin caché y precios cambiados aceptados por la persona.</item>
/// <item>La clave se guarda antes de enviar. Si no hay respuesta, se conserva el envío y el carrito: «Reintentar» manda la
/// misma clave y el mismo contenido, y el servidor devuelve el pedido ya registrado en lugar de crear otro.</item>
/// <item>Mientras haya un envío por verificar no se puede iniciar otro.</item>
/// </list>
/// </summary>
public sealed class EnvioPedidoState(
    ISesionAlmacen almacen,
    IPedidoService pedidos,
    CarritoState carrito,
    MesaState mesa,
    RevalidacionCartaState carta,
    TimeProvider? reloj = null)
{
    public const string ClaveEnvio = "sisweb.envio-pendiente";
    public const string ClavePedidos = "sisweb.mis-pedidos";
    public const string ClaveComensal = "sisweb.comensal";

    /// <summary>Frecuencia del seguimiento con la pantalla activa.</summary>
    public static readonly TimeSpan IntervaloSeguimiento = TimeSpan.FromSeconds(10);

    public const string MensajeVerificando =
        "Estamos verificando tu pedido. No hace falta que vuelvas a pedir: conservamos tu pedido y lo reintentamos con la misma referencia.";

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private readonly List<PedidoPropio> _misPedidos = [];
    private bool _iniciado;

    /// <summary>Identifica a esta persona en la mesa (PROPUESTA: lo emitiría el servidor al validar el QR).</summary>
    public Guid SesionComensalId { get; private set; }

    /// <summary>Envío cuya respuesta no llegó. Null si no hay nada por verificar.</summary>
    public EnvioPendiente? Pendiente { get; private set; }

    public bool Enviando { get; private set; }

    public IReadOnlyList<PedidoPropio> MisPedidos => _misPedidos;

    public event Action? OnChange;

    public IReadOnlyList<PedidoPropio> PedidosDe(string mesaClave)
        => _misPedidos.Where(p => p.MesaClave == mesaClave).OrderByDescending(p => p.RegistradoUtc).ToList();

    public async Task InicializarAsync()
    {
        if (_iniciado)
        {
            return;
        }

        _iniciado = true;
        SesionComensalId = Guid.TryParse(await almacen.LeerAsync(ClaveComensal), out var id) && id != Guid.Empty ? id : Guid.Empty;
        if (SesionComensalId == Guid.Empty)
        {
            SesionComensalId = Guid.NewGuid();
            await almacen.GuardarAsync(ClaveComensal, SesionComensalId.ToString());
        }

        try
        {
            var envio = await almacen.LeerAsync(ClaveEnvio);
            Pendiente = string.IsNullOrWhiteSpace(envio) ? null : JsonSerializer.Deserialize<EnvioPendiente>(envio);
        }
        catch (JsonException)
        {
            Pendiente = null;
        }

        try
        {
            var lista = await almacen.LeerAsync(ClavePedidos);
            if (!string.IsNullOrWhiteSpace(lista) && JsonSerializer.Deserialize<List<PedidoPropio>>(lista) is { } guardados)
            {
                _misPedidos.AddRange(guardados);
            }
        }
        catch (JsonException)
        {
            _misPedidos.Clear();
        }

        OnChange?.Invoke();
    }

    /// <summary>Reglas de la revisión final: las de la entrega 1 más envío por verificar y precios cambiados.</summary>
    public MotivoBloqueo Evaluar() => ReglasConfirmacion.EvaluarEnvio(carrito, mesa, carta, this);

    /// <summary>Revisión final → servidor. Nunca envía si hay un bloqueo; el carrito solo se vacía si se registró.</summary>
    public async Task<ResultadoConfirmacion> ConfirmarAsync(CancellationToken ct = default)
    {
        await InicializarAsync();
        if (Enviando)
        {
            return new ResultadoConfirmacion(EstadoConfirmacion.EnCurso);
        }

        if (Pendiente is not null)
        {
            return new ResultadoConfirmacion(EstadoConfirmacion.Verificando, MotivoBloqueo.EnvioEnVerificacion,
                Mensaje: MensajeVerificando);
        }

        // Lo que depende de la carta (revisión pendiente, sin conexión, restaurante, agotados) se decide después de
        // revalidarla aquí mismo; lo demás (mesa, sesión, carrito vacío o pendiente, pago) bloquea desde ya.
        var motivo = ReglasConfirmacion.Evaluar(carrito, mesa, carta);
        if (!DependeDeLaCarta(motivo) || mesa.Contexto is not { } contexto)
        {
            return Bloqueado(motivo == MotivoBloqueo.Ninguno ? MotivoBloqueo.SinMesa : motivo);
        }

        if (contexto.SesionMesaId is not { } sesionMesa)
        {
            // Contexto guardado por la entrega 1, sin sesión de mesa: hay que volver a escanear.
            return Bloqueado(MotivoBloqueo.SinMesa);
        }

        // Revalidación de precios y disponibilidad justo antes de enviar (sin caché).
        Enviando = true;
        OnChange?.Invoke();
        try
        {
            await carta.RevalidarAntesDeEnviarAsync(contexto.SucursalId, ct);
        }
        finally
        {
            Enviando = false;
        }

        motivo = Evaluar();
        if (motivo != MotivoBloqueo.Ninguno)
        {
            OnChange?.Invoke();
            return Bloqueado(motivo);
        }

        var solicitud = new SolicitudPedido(
            SesionMesaId: sesionMesa,
            SesionComensalId: SesionComensalId,
            VersionCarta: carta.Carta!.Version,
            MedioPago: carrito.MedioPago,
            Comentario: carrito.Comentario,
            Lineas: carrito.LineasParaEnviar());

        // La clave se guarda ANTES de enviar: si la app se cierra a mitad, el reintento usa la misma.
        Pendiente = new EnvioPendiente(Guid.NewGuid().ToString(), contexto, solicitud, _reloj.GetUtcNow(), 0);
        await GuardarPendienteAsync();
        return await EnviarPendienteAsync(ct);
    }

    /// <summary>Reintenta el envío incierto con la misma clave y el mismo contenido.</summary>
    public async Task<ResultadoConfirmacion> ReintentarAsync(CancellationToken ct = default)
    {
        await InicializarAsync();
        if (Enviando)
        {
            return new ResultadoConfirmacion(EstadoConfirmacion.EnCurso);
        }

        return Pendiente is null ? Bloqueado(MotivoBloqueo.Ninguno) : await EnviarPendienteAsync(ct);
    }

    /// <summary>Consulta un pedido propio. Sin conexión no borra nada: la pantalla conserva el último estado.</summary>
    public async Task<ResultadoConsultaPedido> ConsultarAsync(Guid pedidoId, CancellationToken ct = default)
    {
        await InicializarAsync();
        if (mesa.Contexto is not { } contexto)
        {
            return new ResultadoConsultaPedido(EstadoConsulta.NoEncontrado);
        }

        try
        {
            var pedido = await pedidos.ConsultarAsync(contexto, SesionComensalId, pedidoId, ct);
            return pedido is null
                ? new ResultadoConsultaPedido(EstadoConsulta.NoEncontrado)
                : new ResultadoConsultaPedido(EstadoConsulta.Encontrado, pedido);
        }
        catch (Exception ex) when (EsFalloDeRed(ex, ct))
        {
            return new ResultadoConsultaPedido(EstadoConsulta.SinConexion);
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

    private async Task<ResultadoConfirmacion> EnviarPendienteAsync(CancellationToken ct)
    {
        var envio = Pendiente!;
        Enviando = true;
        OnChange?.Invoke();
        ResultadoEnvioPedido respuesta;
        try
        {
            respuesta = await pedidos.EnviarAsync(envio.Contexto, envio.Solicitud, envio.ClaveIdempotencia, ct);
        }
        catch (Exception ex) when (EsFalloDeRed(ex, ct))
        {
            // Incierto: el pedido pudo registrarse. Se conserva la clave y el carrito.
            Pendiente = envio with { Intentos = envio.Intentos + 1 };
            await GuardarPendienteAsync();
            return new ResultadoConfirmacion(EstadoConfirmacion.Verificando, MotivoBloqueo.EnvioEnVerificacion,
                Mensaje: MensajeVerificando);
        }
        finally
        {
            Enviando = false;
            OnChange?.Invoke();
        }

        // Hubo respuesta: el envío ya no es incierto.
        Pendiente = null;
        await GuardarPendienteAsync();
        switch (respuesta.Estado)
        {
            case EstadoEnvio.Registrado when respuesta.Pedido is { } pedido:
                if (_misPedidos.All(p => p.Id != pedido.Id))
                {
                    _misPedidos.Add(new PedidoPropio(pedido.Id, pedido.Numero, envio.Contexto.Clave, pedido.RegistradoUtc, pedido.Total));
                    await almacen.GuardarAsync(ClavePedidos, JsonSerializer.Serialize(_misPedidos));
                }

                // Solo se vacía si el carrito sigue siendo exactamente lo que se envió (pudo editarse mientras se verificaba).
                if (carrito.MesaClave == envio.Contexto.Clave
                    && carrito.LineasParaEnviar().SequenceEqual(envio.Solicitud.Lineas)
                    && carrito.Comentario == envio.Solicitud.Comentario)
                {
                    carrito.VaciarTrasEnvio();
                }

                OnChange?.Invoke();
                return new ResultadoConfirmacion(EstadoConfirmacion.Enviado, Pedido: pedido,
                    Mensaje: respuesta.Repetido ? "Tu pedido ya estaba registrado: no se duplicó." : "Pedido registrado.");

            case EstadoEnvio.CartaCambiada:
                // Se revalida para marcar precios anteriores/nuevos y agotados. El carrito se conserva.
                await carta.RevalidarAntesDeEnviarAsync(envio.Contexto.SucursalId, ct);
                return new ResultadoConfirmacion(EstadoConfirmacion.CartaCambiada, Evaluar(), Cambios: respuesta.Cambios,
                    Mensaje: respuesta.Mensaje ?? "La carta cambió. Revisa tu pedido y vuelve a confirmar.");

            case EstadoEnvio.SesionInvalida:
                return new ResultadoConfirmacion(EstadoConfirmacion.SesionInvalida, MotivoBloqueo.SesionVencida,
                    Mensaje: respuesta.Mensaje ?? MensajesQr.EnvioBloqueado);

            case EstadoEnvio.RestauranteNoDisponible:
                await carta.RevalidarAsync(envio.Contexto.SucursalId, ct);
                return new ResultadoConfirmacion(EstadoConfirmacion.Bloqueado, MotivoBloqueo.RestauranteNoDisponible,
                    Mensaje: ReglasConfirmacion.Mensaje(MotivoBloqueo.RestauranteNoDisponible));

            default:
                return new ResultadoConfirmacion(EstadoConfirmacion.Rechazado,
                    Mensaje: respuesta.Mensaje ?? "No se pudo registrar el pedido. Revisa tu carrito.");
        }
    }

    private static bool DependeDeLaCarta(MotivoBloqueo motivo) => motivo is MotivoBloqueo.Ninguno
        or MotivoBloqueo.CartaSinRevalidar or MotivoBloqueo.SinConexion
        or MotivoBloqueo.RestauranteNoDisponible or MotivoBloqueo.ProductosNoDisponibles;

    private static ResultadoConfirmacion Bloqueado(MotivoBloqueo motivo)
        => new(EstadoConfirmacion.Bloqueado, motivo, Mensaje: ReglasConfirmacion.Mensaje(motivo));

    private static bool EsFalloDeRed(Exception ex, CancellationToken ct)
        => ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested);

    private Task GuardarPendienteAsync() => Pendiente is null
        ? almacen.EliminarAsync(ClaveEnvio)
        : almacen.GuardarAsync(ClaveEnvio, JsonSerializer.Serialize(Pendiente));
}
