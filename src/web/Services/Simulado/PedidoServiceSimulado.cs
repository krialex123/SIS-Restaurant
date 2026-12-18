using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador SIMULADO del servidor de pedidos. En main (PR #35) ya existen POST /api/v1/public/pedidos y GET /api/v1/public/pedidos/{id};
/// esta clase mantiene el modo simulado dentro del navegador (sessionStorage): no crea pedidos, ventas
/// ni pagos reales y nada llega al POS.
/// <para>Hace lo que se propone que haga el servidor: valida la sesión de la mesa y vuelve a validar el QR, revisa
/// cantidades (1 a 20 por línea, sin recortar), observaciones y comentario (140), medio de pago (solo caja), la versión de
/// la carta, la disponibilidad del restaurante y de cada plato; recalcula el total con los precios vigentes; respeta la
/// Idempotency-Key (misma clave y contenido devuelve el mismo pedido; otro contenido, conflicto) y solo muestra pedidos
/// de la misma sesión de mesa y comensal.</para>
/// <para>Estados simulados por tiempo (cada <c>paso</c>): Enviado, Aceptado, En preparación, Listo y Entregado. Mesa 07
/// (demo-caja-rechaza): rechazado tras un paso. Ver <see cref="EscenarioPedidoDemo"/>.</para>
/// <para>Revisión del PR #32: la sesión se valida contra la atención vigente (<see cref="IMesaService.VerificarSesionAsync"/>);
/// la recuperación por Idempotency-Key solo devuelve el pedido a la misma mesa, atención y comensal; el pago ya NO se simula por
/// tiempo: lo registra el POS con <see cref="RegistrarCobroAsync"/> (individual, agrupado o mesa completa; en línea, deshabilitado)
/// y un pedido nunca se cobra dos veces.</para>
/// </summary>
public sealed class PedidoServiceSimulado(
    ISesionAlmacen almacen,
    ICatalogoService catalogo,
    IMesaService mesas,
    TimeProvider? reloj = null,
    TimeSpan? paso = null,
    AjustesCartaDemo? ajustes = null) : IPedidoService
{
    public const string Clave = "sisweb.demo.servidor-pedidos";
    public static readonly TimeSpan PasoPorDefecto = TimeSpan.FromSeconds(15);
    public const decimal AumentoDemo = 2.00m;
    /// <summary>Motivo que ve el cliente: amable y sin detalles internos de caja o cocina.</summary>
    public const string MotivoRechazoDemo = "El restaurante no pudo atender tu pedido en este momento. No se te cobrará nada (DEMO).";

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private readonly TimeSpan _paso = paso is { } p && p > TimeSpan.Zero ? p : PasoPorDefecto;
    private Servidor? _servidor;

    public bool EsSimulado => true;

    /// <summary>Cantidad de pedidos registrados (para pruebas: un reintento no debe duplicar).</summary>
    public async Task<int> ContarAsync() => (await CargarAsync()).Pedidos.Count;

    public async Task<ResultadoEnvioPedido> EnviarAsync(ContextoMesa contexto, SolicitudPedido solicitud,
        string claveIdempotencia, CancellationToken ct = default)
    {
        var servidor = await CargarAsync();
        var contenido = JsonSerializer.Serialize(solicitud);

        // 1. Sesión vigente PRIMERO (segunda revisión PR #32): incluso para recuperar un pedido por Idempotency-Key, la sesión
        //    autenticada del solicitante debe estar vigente (no vencida, atención abierta, QR activo y comensal registrado).
        //    Nunca se devuelven datos a una sesión vencida, cerrada o revocada.
        var comensalSolicitante = contexto.SesionComensalId ?? solicitud.SesionComensalId;
        var sesion = contexto.SesionMesaId is null || comensalSolicitante == Guid.Empty
            ? EstadoSesionMesa.SinSesion
            : await mesas.VerificarSesionAsync(contexto, comensalSolicitante, ct);
        if (sesion != EstadoSesionMesa.Vigente)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.SesionInvalida, Mensaje: MensajesQr.Sesion(sesion), Sesion: sesion);
        }

        // 2. Idempotency-Key: con la sesión vigente comprobada, un reintento devuelve el pedido ya registrado, sin crear otro.
        //    Si la clave pertenece a otra mesa, atención o comensal (o el cuerpo intenta suplantar a otro), se rechaza sin datos.
        if (servidor.Pedidos.FirstOrDefault(x => x.ClaveIdempotencia == claveIdempotencia) is { } previo)
        {
            if (previo.MesaClave != contexto.ClaveMesa || previo.SesionMesaId != contexto.SesionMesaId
                || previo.SesionMesaId != solicitud.SesionMesaId || previo.SesionComensalId != solicitud.SesionComensalId
                || (contexto.SesionComensalId is { } propio && propio != solicitud.SesionComensalId))
            {
                return new ResultadoEnvioPedido(EstadoEnvio.NoAutorizado,
                    Mensaje: "No pudimos verificar ese pedido con tu sesión de mesa. Pide ayuda al personal.");
            }

            return previo.Contenido == contenido
                ? new ResultadoEnvioPedido(EstadoEnvio.Registrado, Calcular(previo, servidor), Repetido: true)
                : new ResultadoEnvioPedido(EstadoEnvio.ConflictoIdempotencia,
                    Mensaje: "La clave de reintento ya se usó con otro contenido.");
        }

        if (solicitud.SesionMesaId != contexto.SesionMesaId
            || (contexto.SesionComensalId is { } propioNuevo && propioNuevo != solicitud.SesionComensalId))
        {
            return new ResultadoEnvioPedido(EstadoEnvio.SesionInvalida, Mensaje: MensajesQr.Sesion(EstadoSesionMesa.SinSesion),
                Sesion: EstadoSesionMesa.SinSesion);
        }

        // 3. Reglas del contenido. Nada se recorta: si algo no cumple, se rechaza todo.
        if (Validar(solicitud) is { } error)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.Invalido, Mensaje: error);
        }

        // 4. Caso demo-cambia-precio: el local cambia la carta justo antes de que llegue el pedido (una vez por sesión).
        var escenario = MesaServiceSimulado.EscenarioDe(contexto.MesaId);
        var cartaActual = await catalogo.ObtenerCartaSinCacheAsync(contexto.SucursalId, ct);
        if (escenario == EscenarioPedidoDemo.CambiaPrecio && ajustes is not null
            && servidor.CambiosAplicados.Add(solicitud.SesionMesaId))
        {
            var distintos = solicitud.Lineas.Select(l => l.ProductoId).Distinct().ToList();
            var cambios = new List<(Guid, decimal?, bool?)>();
            if (cartaActual.Productos.FirstOrDefault(x => x.Id == distintos[0]) is { } primero)
            {
                cambios.Add((primero.Id, primero.Precio + AumentoDemo, null));
            }

            if (distintos.Count > 1)
            {
                cambios.Add((distintos[^1], null, false));
            }

            await ajustes.RegistrarAsync(contexto.SucursalId, cambios);
            if (!await GuardarAsync())
            {
                servidor.CambiosAplicados.Remove(solicitud.SesionMesaId);
                return new ResultadoEnvioPedido(EstadoEnvio.ErrorAlmacenamiento,
                    Mensaje: "No pudimos guardar el estado del servidor simulado. Inténtalo de nuevo.");
            }
            cartaActual = await catalogo.ObtenerCartaSinCacheAsync(contexto.SucursalId, ct);
        }

        // 5. Restaurante y carta vigente.
        if (!cartaActual.RestauranteDisponible)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.RestauranteNoDisponible,
                Mensaje: "El restaurante no está recibiendo pedidos en este momento.");
        }

        var noDisponibles = solicitud.Lineas.Select(l => l.ProductoId).Distinct()
            .Select(id => (Id: id, Producto: cartaActual.Productos.FirstOrDefault(x => x.Id == id && x.Publicado)))
            .Where(x => x.Producto is not { Disponible: true })
            .Select(x => new CambioProducto(x.Id, x.Producto?.Nombre ?? "Producto retirado", x.Producto?.Precio, false))
            .ToList();
        if (solicitud.VersionCarta != cartaActual.Version || noDisponibles.Count > 0)
        {
            var cambios = solicitud.Lineas.Select(l => l.ProductoId).Distinct()
                .Select(id => cartaActual.Productos.FirstOrDefault(x => x.Id == id && x.Publicado) is { } x
                    ? new CambioProducto(id, x.Nombre, x.Precio, x.Disponible)
                    : new CambioProducto(id, "Producto retirado", null, false))
                .ToList();
            return new ResultadoEnvioPedido(EstadoEnvio.CartaCambiada, Cambios: cambios,
                Mensaje: "La carta cambió antes de registrar tu pedido. Revisa los precios y la disponibilidad.");
        }

        // 6. Registro con precios del servidor (precio histórico por línea).
        var lineas = solicitud.Lineas.Select(l =>
        {
            var producto = cartaActual.Productos.First(x => x.Id == l.ProductoId);
            return new LineaPedidoDto(producto.Id, producto.Nombre, l.Cantidad, producto.Precio, l.Observacion);
        }).ToList();
        servidor.UltimoNumero++;
        var pedido = new PedidoDto(
            Id: Guid.NewGuid(),
            Numero: $"DEMO-{servidor.UltimoNumero:D4}",
            SucursalId: contexto.SucursalId,
            Sede: contexto.Sede,
            MesaNumero: contexto.Numero,
            RegistradoUtc: _reloj.GetUtcNow(),
            Moneda: cartaActual.Moneda,
            Total: lineas.Sum(l => l.Subtotal),
            MedioPago: solicitud.MedioPago,
            Estado: EstadoPedido.Enviado,
            EstadoPago: EstadoPago.PendienteEnCaja,
            MotivoRechazo: null,
            Comentario: solicitud.Comentario,
            Lineas: lineas);
        var registrado = new PedidoRegistrado(pedido, claveIdempotencia, contenido, solicitud.SesionMesaId,
            solicitud.SesionComensalId, contexto.ClaveMesa, escenario, contexto.MesaId);
        servidor.Pedidos.Add(registrado);
        if (!await GuardarAsync())
        {
            servidor.Pedidos.Remove(registrado);
            servidor.UltimoNumero--;
            return new ResultadoEnvioPedido(EstadoEnvio.ErrorAlmacenamiento,
                Mensaje: "No pudimos guardar tu pedido en este navegador. No se registró nada; puedes reintentar con la misma referencia sin duplicar.");
        }

        // 7. Caso demo-envio-incierto: el pedido quedó registrado, pero la respuesta se pierde la primera vez.
        if (escenario == EscenarioPedidoDemo.EnvioIncierto)
        {
            throw new HttpRequestException("Simulación: se perdió la respuesta del servidor (el pedido sí se registró).");
        }

        return new ResultadoEnvioPedido(EstadoEnvio.Registrado, Calcular(registrado, servidor));
    }

    public async Task<PedidoDto?> ConsultarAsync(ContextoMesa contexto, Guid sesionComensalId, Guid pedidoId,
        CancellationToken ct = default)
    {
        var sesion = await VerificarAutorizacionConsultaAsync(contexto, sesionComensalId, ct);
        if (sesion != EstadoSesionMesa.Vigente)
        {
            return null;
        }

        var servidor = await CargarAsync();
        var registrado = servidor.Pedidos.FirstOrDefault(x => x.Pedido.Id == pedidoId);

        // Solo pedidos propios: misma mesa, misma sesión de mesa y mismo comensal.
        return registrado is not null && EsPropio(registrado, contexto, sesionComensalId) ? Calcular(registrado, servidor) : null;
    }

    public async Task<IReadOnlyList<PedidoDto>> ListarPropiosAsync(ContextoMesa contexto, Guid sesionComensalId, CancellationToken ct = default)
    {
        var sesion = await VerificarAutorizacionConsultaAsync(contexto, sesionComensalId, ct);
        if (sesion != EstadoSesionMesa.Vigente)
        {
            return [];
        }

        var servidor = await CargarAsync();
        return servidor.Pedidos.Where(r => EsPropio(r, contexto, sesionComensalId))
            .OrderByDescending(r => r.Pedido.RegistradoUtc)
            .Select(r => Calcular(r, servidor))
            .ToList();
    }

    /// <summary>
    /// Valida la vigencia de la sesión antes de devolver pedidos en consultas o listados.
    /// Si la sesión venció, la atención se cerró o el QR fue revocado, lanza <see cref="SesionPedidoInvalidaException"/>
    /// para que la interfaz pida volver a escanear el QR sin exponer información. Si simplemente se consultó con un
    /// comensal ajeno a la atención activa, devuelve <see cref="EstadoSesionMesa.ComensalNoRegistrado"/> (sin filtrar datos).
    /// </summary>
    private async Task<EstadoSesionMesa> VerificarAutorizacionConsultaAsync(ContextoMesa contexto, Guid sesionComensalId, CancellationToken ct)
    {
        var sesion = contexto.SesionMesaId is null || sesionComensalId == Guid.Empty
            ? EstadoSesionMesa.SinSesion
            : await mesas.VerificarSesionAsync(contexto, sesionComensalId, ct);
        if (sesion is EstadoSesionMesa.Vencida or EstadoSesionMesa.AtencionCerrada or EstadoSesionMesa.QrRevocado
            or EstadoSesionMesa.SinSesion or EstadoSesionMesa.OtraMesa)
        {
            throw new SesionPedidoInvalidaException(sesion, MensajesQr.Sesion(sesion));
        }

        if (sesion == EstadoSesionMesa.ComensalNoRegistrado && contexto.SesionComensalId == sesionComensalId)
        {
            throw new SesionPedidoInvalidaException(sesion, MensajesQr.Sesion(sesion));
        }

        return sesion;
    }

    /// <summary>
    /// SOLO POS (simulado): todos los pedidos de una atención, de todos los comensales. La web del cliente nunca lo usa.
    /// </summary>
    public async Task<IReadOnlyList<PedidoDto>> PedidosDeAtencionAsync(Guid sucursalId, Guid mesaId, Guid sesionMesaId)
    {
        var servidor = await CargarAsync();
        return servidor.Pedidos
            .Where(r => r.Pedido.SucursalId == sucursalId && r.MesaId == mesaId && r.SesionMesaId == sesionMesaId)
            .OrderBy(r => r.Pedido.RegistradoUtc)
            .Select(r => Calcular(r, servidor))
            .ToList();
    }

    /// <summary>SOLO POS (simulado): comensal que registró un pedido (para agrupar la cuenta en la pantalla de caja).</summary>
    public async Task<Guid?> ComensalDeAsync(Guid pedidoId)
        => (await CargarAsync()).Pedidos.FirstOrDefault(r => r.Pedido.Id == pedidoId)?.SesionComensalId;

    /// <summary>
    /// SIMULA el cobro desde el POS (POST /api/v1/pos/cobros, PROPUESTA). Reglas:
    /// <list type="bullet">
    /// <item>Individual: pedidos del comensal indicado (todos sus pendientes si no se eligen).</item>
    /// <item>Agrupado: los pedidos elegidos, de uno o varios comensales de la misma atención.</item>
    /// <item>Mesa completa: todos los consumos pendientes de la atención.</item>
    /// <item>En línea: deshabilitado hasta integrar una pasarela.</item>
    /// <item>Un pedido rechazado no se cobra; uno ya cobrado no se cobra otra vez (<see cref="EstadoCobro.YaCobrado"/>).</item>
    /// <item>La misma Idempotency-Key devuelve el mismo cobro (un doble clic en caja no cobra dos veces).</item>
    /// </list>
    /// </summary>
    public async Task<ResultadoCobro> RegistrarCobroAsync(SolicitudCobro solicitud, string claveIdempotencia)
    {
        var servidor = await CargarAsync();
        if (!ModalidadesPago.Habilitada(solicitud.Modalidad))
        {
            return new ResultadoCobro(EstadoCobro.ModalidadNoHabilitada,
                Mensaje: "El pago en línea estará disponible cuando se integre la pasarela de pagos.");
        }

        var contenido = JsonSerializer.Serialize(solicitud);
        if (servidor.Cobros.FirstOrDefault(c => c.ClaveIdempotencia == claveIdempotencia) is { } previo)
        {
            return previo.Contenido == contenido
                ? new ResultadoCobro(EstadoCobro.Registrado, previo.Numero, previo.Total, previo.PedidoIds, Repetido: true)
                : new ResultadoCobro(EstadoCobro.Invalido, Mensaje: "La clave de reintento del cobro ya se usó con otro contenido.");
        }

        var atencion = servidor.Pedidos
            .Where(r => r.Pedido.SucursalId == solicitud.SucursalId && r.MesaId == solicitud.MesaId && r.SesionMesaId == solicitud.SesionMesaId)
            .ToList();
        List<PedidoRegistrado> seleccion;
        switch (solicitud.Modalidad)
        {
            case ModalidadPago.Individual:
                if (solicitud.SesionComensalId is not { } comensal)
                {
                    return new ResultadoCobro(EstadoCobro.Invalido, Mensaje: "El pago individual necesita el comensal que paga.");
                }

                if (solicitud.PedidoIds.Count == 0)
                {
                    seleccion = atencion.Where(r => r.SesionComensalId == comensal && Calcular(r, servidor).PendienteDePago).ToList();
                }
                else
                {
                    seleccion = atencion.Where(r => solicitud.PedidoIds.Contains(r.Pedido.Id)).ToList();
                    if (seleccion.Count != solicitud.PedidoIds.Distinct().Count() || seleccion.Any(r => r.SesionComensalId != comensal))
                    {
                        return new ResultadoCobro(EstadoCobro.Invalido, Mensaje: "En el pago individual solo se cobran pedidos de ese comensal.");
                    }
                }

                break;
            case ModalidadPago.Agrupado:
                seleccion = atencion.Where(r => solicitud.PedidoIds.Contains(r.Pedido.Id)).ToList();
                if (solicitud.PedidoIds.Count == 0 || seleccion.Count != solicitud.PedidoIds.Distinct().Count())
                {
                    return new ResultadoCobro(EstadoCobro.Invalido, Mensaje: "Elige pedidos de esta misma atención para la cuenta agrupada.");
                }

                break;
            default:
                seleccion = atencion.Where(r => Calcular(r, servidor).PendienteDePago).ToList();
                break;
        }

        var calculados = seleccion.Select(r => Calcular(r, servidor)).ToList();
        if (calculados.FirstOrDefault(p => p.EstadoPago == EstadoPago.Pagado) is { } cobrado)
        {
            return new ResultadoCobro(EstadoCobro.YaCobrado,
                Mensaje: $"El pedido {cobrado.Numero} ya fue cobrado ({cobrado.CobroNumero}). No se registra un segundo cobro.");
        }

        if (calculados.FirstOrDefault(p => p.Estado == EstadoPedido.Rechazado) is { } rechazado)
        {
            return new ResultadoCobro(EstadoCobro.PedidoNoCobrable, Mensaje: $"El pedido {rechazado.Numero} fue rechazado: no se cobra.");
        }

        if (calculados.Count == 0)
        {
            return new ResultadoCobro(EstadoCobro.SinPedidosPendientes, Mensaje: "No hay consumos pendientes de pago.");
        }

        servidor.UltimoCobro++;
        var cobro = new CobroRegistrado($"COBRO-{servidor.UltimoCobro:D4}", claveIdempotencia, contenido, solicitud.Modalidad,
            calculados.Select(p => p.Id).ToList(), calculados.Sum(p => p.Total), _reloj.GetUtcNow());
        servidor.Cobros.Add(cobro);
        if (!await GuardarAsync())
        {
            servidor.Cobros.Remove(cobro);
            servidor.UltimoCobro--;
            return new ResultadoCobro(EstadoCobro.ErrorAlmacenamiento,
                Mensaje: "No pudimos guardar el cobro en el almacenamiento. El pedido sigue pendiente de pago.");
        }

        return new ResultadoCobro(EstadoCobro.Registrado, cobro.Numero, cobro.Total, cobro.PedidoIds);
    }

    private static bool EsPropio(PedidoRegistrado r, ContextoMesa contexto, Guid sesionComensalId)
        => r.MesaClave == contexto.ClaveMesa && r.SesionMesaId == contexto.SesionMesaId && r.SesionComensalId == sesionComensalId
           && sesionComensalId != Guid.Empty && (contexto.SesionComensalId is null || contexto.SesionComensalId == sesionComensalId);

    private static string? Validar(SolicitudPedido s)
    {
        if (s.Lineas.Count == 0)
        {
            return "El pedido no tiene productos.";
        }

        if (s.Lineas.Any(l => l.Cantidad < 1 || l.Cantidad > CarritoState.CantidadMaxima))
        {
            return $"Cada línea debe tener entre 1 y {CarritoState.CantidadMaxima} unidades.";
        }

        if (s.Lineas.Any(l => l.Observacion is { Length: > CarritoState.ObservacionMaxima }))
        {
            return $"Cada observación admite hasta {CarritoState.ObservacionMaxima} caracteres.";
        }

        if (s.Comentario is { Length: > CarritoState.ComentarioMaximo })
        {
            return $"El comentario admite hasta {CarritoState.ComentarioMaximo} caracteres.";
        }

        return MediosPago.EstaHabilitado(s.MedioPago) ? null : "El medio de pago no está habilitado. Se paga en caja.";
    }

    /// <summary>
    /// Estado según el tiempo transcurrido (simulación de caja y cocina) y pago según los cobros registrados por el POS.
    /// Las líneas y precios del pedido NO se recalculan: un bloqueo o cambio de precio posterior no altera un pedido aceptado.
    /// </summary>
    private PedidoDto Calcular(PedidoRegistrado r, Servidor servidor)
    {
        var cobro = servidor.Cobros.FirstOrDefault(c => c.PedidoIds.Contains(r.Pedido.Id));
        var pasos = (int)Math.Floor((_reloj.GetUtcNow() - r.Pedido.RegistradoUtc) / _paso);
        if (r.Escenario == EscenarioPedidoDemo.CajaRechaza)
        {
            return pasos < 1 ? r.Pedido : r.Pedido with { Estado = EstadoPedido.Rechazado, MotivoRechazo = MotivoRechazoDemo };
        }

        var estado = pasos switch
        {
            <= 0 => EstadoPedido.Enviado,
            1 => EstadoPedido.Aceptado,
            2 => EstadoPedido.EnPreparacion,
            3 => EstadoPedido.Listo,
            _ => EstadoPedido.Entregado,
        };
        return cobro is null
            ? r.Pedido with { Estado = estado, EstadoPago = EstadoPago.PendienteEnCaja }
            : r.Pedido with
            {
                Estado = estado,
                EstadoPago = EstadoPago.Pagado,
                ModalidadCobro = cobro.Modalidad,
                CobroNumero = cobro.Numero,
                PagadoUtc = cobro.RegistradoUtc,
            };
    }

    private async Task<Servidor> CargarAsync()
    {
        if (_servidor is not null)
        {
            return _servidor;
        }

        try
        {
            var (_, json) = await almacen.IntentarLeerAsync(Clave);
            _servidor = string.IsNullOrWhiteSpace(json) ? new Servidor() : JsonSerializer.Deserialize<Servidor>(json) ?? new Servidor();
        }
        catch (JsonException)
        {
            _servidor = new Servidor();
        }

        return _servidor;
    }

    /// <summary>Simulación del servidor: si el navegador no deja guardar, sigue en memoria mientras la pestaña esté abierta.</summary>
    private Task<bool> GuardarAsync() => almacen.GuardarVerificadoAsync(Clave, JsonSerializer.Serialize(_servidor));

    private sealed record PedidoRegistrado(
        PedidoDto Pedido,
        string ClaveIdempotencia,
        string Contenido,
        Guid SesionMesaId,
        Guid SesionComensalId,
        string MesaClave,
        EscenarioPedidoDemo Escenario,
        Guid MesaId = default);

    private sealed record CobroRegistrado(
        string Numero,
        string ClaveIdempotencia,
        string Contenido,
        ModalidadPago Modalidad,
        List<Guid> PedidoIds,
        decimal Total,
        DateTimeOffset RegistradoUtc);

    private sealed class Servidor
    {
        public List<PedidoRegistrado> Pedidos { get; set; } = [];

        public int UltimoNumero { get; set; }

        /// <summary>Sesiones de mesa en las que ya se aplicó el cambio de precio de la demo.</summary>
        public HashSet<Guid> CambiosAplicados { get; set; } = [];

        public List<CobroRegistrado> Cobros { get; set; } = [];

        public int UltimoCobro { get; set; }
    }
}
