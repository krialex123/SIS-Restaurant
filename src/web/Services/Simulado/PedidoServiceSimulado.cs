using System.Text.Json;
using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>
/// Adaptador SIMULADO del servidor de pedidos. Reemplaza a POST /api/v1/public/pedidos y GET /api/v1/public/pedidos/{id},
/// que NO existen en la API. Corre dentro del navegador y guarda sus datos en sessionStorage: no crea pedidos, ventas
/// ni pagos reales y nada llega al POS.
/// <para>Hace lo que se propone que haga el servidor: valida la sesión de la mesa y vuelve a validar el QR, revisa
/// cantidades (1 a 20 por línea, sin recortar), observaciones y comentario (140), medio de pago (solo caja), la versión de
/// la carta, la disponibilidad del restaurante y de cada plato; recalcula el total con los precios vigentes; respeta la
/// Idempotency-Key (misma clave y contenido devuelve el mismo pedido; otro contenido, conflicto) y solo muestra pedidos
/// de la misma sesión de mesa y comensal.</para>
/// <para>Estados simulados por tiempo (cada <c>paso</c>): Enviado, Aceptado, En preparación, Listo, Entregado y, un paso
/// después, pago registrado en caja. Mesa 07 (demo-caja-rechaza): rechazado tras un paso. Ver <see cref="EscenarioPedidoDemo"/>.</para>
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
    public const string MotivoRechazoDemo = "Caja no pudo atender la solicitud: un plato se agotó en cocina (DEMO).";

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

        // 1. Idempotency-Key: un reintento devuelve el pedido ya registrado, sin crear otro.
        if (servidor.Pedidos.FirstOrDefault(x => x.ClaveIdempotencia == claveIdempotencia) is { } previo)
        {
            return previo.Contenido == contenido
                ? new ResultadoEnvioPedido(EstadoEnvio.Registrado, Calcular(previo), Repetido: true)
                : new ResultadoEnvioPedido(EstadoEnvio.ConflictoIdempotencia,
                    Mensaje: "La clave de reintento ya se usó con otro contenido.");
        }

        // 2. Sesión: el QR se vuelve a validar y la sesión debe seguir vigente y ser la de esa mesa.
        var qr = await mesas.ValidarAsync(contexto.Token, ct);
        if (qr.Estado != EstadoQr.Valido || qr.Contexto is not { } vigente || vigente.MesaId != contexto.MesaId
            || vigente.SucursalId != contexto.SucursalId || !contexto.Vigente(_reloj.GetUtcNow())
            || contexto.SesionMesaId is null || solicitud.SesionMesaId != contexto.SesionMesaId
            || solicitud.SesionComensalId == Guid.Empty)
        {
            return new ResultadoEnvioPedido(EstadoEnvio.SesionInvalida,
                Mensaje: qr.Estado == EstadoQr.Revocado ? MensajesQr.Titulo(EstadoQr.Revocado) : MensajesQr.EnvioBloqueado);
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
            && servidor.CambiosAplicados.Add(contexto.SesionMesaId.Value))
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
            await GuardarAsync();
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
        var registrado = new PedidoRegistrado(pedido, claveIdempotencia, contenido, contexto.SesionMesaId.Value,
            solicitud.SesionComensalId, contexto.Clave, escenario);
        servidor.Pedidos.Add(registrado);
        await GuardarAsync();

        // 7. Caso demo-envio-incierto: el pedido quedó registrado, pero la respuesta se pierde la primera vez.
        if (escenario == EscenarioPedidoDemo.EnvioIncierto)
        {
            throw new HttpRequestException("Simulación: se perdió la respuesta del servidor (el pedido sí se registró).");
        }

        return new ResultadoEnvioPedido(EstadoEnvio.Registrado, Calcular(registrado));
    }

    public async Task<PedidoDto?> ConsultarAsync(ContextoMesa contexto, Guid sesionComensalId, Guid pedidoId,
        CancellationToken ct = default)
    {
        var servidor = await CargarAsync();
        var registrado = servidor.Pedidos.FirstOrDefault(x => x.Pedido.Id == pedidoId);

        // Solo pedidos propios: misma mesa, misma sesión de mesa y mismo comensal.
        return registrado is not null && registrado.MesaClave == contexto.Clave
               && registrado.SesionMesaId == contexto.SesionMesaId && registrado.SesionComensalId == sesionComensalId
            ? Calcular(registrado)
            : null;
    }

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

    /// <summary>Estado según el tiempo transcurrido (simulación de caja y cocina).</summary>
    private PedidoDto Calcular(PedidoRegistrado r)
    {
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
        return r.Pedido with { Estado = estado, EstadoPago = pasos >= 5 ? EstadoPago.Pagado : EstadoPago.PendienteEnCaja };
    }

    private async Task<Servidor> CargarAsync()
    {
        if (_servidor is not null)
        {
            return _servidor;
        }

        try
        {
            var json = await almacen.LeerAsync(Clave);
            _servidor = string.IsNullOrWhiteSpace(json) ? new Servidor() : JsonSerializer.Deserialize<Servidor>(json) ?? new Servidor();
        }
        catch (JsonException)
        {
            _servidor = new Servidor();
        }

        return _servidor;
    }

    private Task GuardarAsync() => almacen.GuardarAsync(Clave, JsonSerializer.Serialize(_servidor));

    private sealed record PedidoRegistrado(
        PedidoDto Pedido,
        string ClaveIdempotencia,
        string Contenido,
        Guid SesionMesaId,
        Guid SesionComensalId,
        string MesaClave,
        EscenarioPedidoDemo Escenario);

    private sealed class Servidor
    {
        public List<PedidoRegistrado> Pedidos { get; set; } = [];

        public int UltimoNumero { get; set; }

        /// <summary>Sesiones de mesa en las que ya se aplicó el cambio de precio de la demo.</summary>
        public HashSet<Guid> CambiosAplicados { get; set; } = [];
    }
}
