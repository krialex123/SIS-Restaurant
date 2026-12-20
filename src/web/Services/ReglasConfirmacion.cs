using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Por qué no se puede confirmar el pedido DEMO. <see cref="Ninguno"/> significa que sí se puede.</summary>
public enum MotivoBloqueo
{
    Ninguno,
    SinMesa,
    SesionVencida,
    CarritoVacio,

    /// <summary>Carrito anterior sin contexto de mesa: el usuario debe elegir usarlo en esta mesa o empezar uno nuevo.</summary>
    CarritoPendienteDeValidar,

    /// <summary>La carta de la sede todavía se está consultando (o no se consultó).</summary>
    CartaSinRevalidar,

    /// <summary>No se pudo revalidar la carta por un problema de conexión. Se puede reintentar.</summary>
    SinConexion,

    /// <summary>La carta vigente dice RestauranteDisponible = false.</summary>
    RestauranteNoDisponible,

    ProductosNoDisponibles,

    /// <summary>El medio de pago elegido no está habilitado (p. ej. en línea sin pasarela).</summary>
    MedioPagoNoHabilitado,

    /// <summary>Entrega 2: cambió el precio de algún plato y la persona todavía no aceptó el nuevo.</summary>
    CambiosDePrecioSinConfirmar,

    /// <summary>Entrega 2: hay un envío sin respuesta. Hay que resolverlo (reintentar) antes de iniciar otro.</summary>
    EnvioEnVerificacion,

    /// <summary>Revisión PR #32: el navegador no puede conservar la clave de reintento; enviar sin respaldo podría duplicar.</summary>
    AlmacenNoDisponible,

    /// <summary>Revisión PR #32: cambió la mesa, la atención o el comensal mientras se preparaba o verificaba el envío.</summary>
    ContextoCambiado,
}

/// <summary>
/// Reglas para confirmar el pedido DEMO. La interfaz deshabilita el botón con <see cref="Evaluar"/> y
/// <see cref="ConfirmarDemo"/> vuelve a evaluarlas en el momento del clic. La demo no crea pedidos ni pagos reales.
/// </summary>
public static class ReglasConfirmacion
{
    public static MotivoBloqueo Evaluar(CarritoState carrito, MesaState mesa, RevalidacionCartaState carta)
    {
        if (mesa.Contexto is not { } contexto)
        {
            return MotivoBloqueo.SinMesa;
        }

        if (!mesa.SesionVigente || (carta.SucursalId == contexto.SucursalId && carta.Estado == EstadoCarta.SesionInvalida))
        {
            return MotivoBloqueo.SesionVencida;
        }

        if (carrito.Vacio)
        {
            return MotivoBloqueo.CarritoVacio;
        }

        if (carrito.PendienteDeValidar(contexto.Clave))
        {
            return MotivoBloqueo.CarritoPendienteDeValidar;
        }

        if (carta.SucursalId == contexto.SucursalId && carta.Estado == EstadoCarta.SinConexion)
        {
            return MotivoBloqueo.SinConexion;
        }

        if (!carta.VigentePara(contexto.SucursalId))
        {
            return MotivoBloqueo.CartaSinRevalidar;
        }

        if (carta.Carta is { RestauranteDisponible: false })
        {
            return MotivoBloqueo.RestauranteNoDisponible;
        }

        if (carrito.TieneNoDisponibles)
        {
            return MotivoBloqueo.ProductosNoDisponibles;
        }

        return MediosPago.EstaHabilitado(carrito.MedioPago) ? MotivoBloqueo.Ninguno : MotivoBloqueo.MedioPagoNoHabilitado;
    }

    /// <summary>
    /// Reglas de la revisión final antes de enviar (entrega 2): las de <see cref="Evaluar"/> y, además, que no haya un
    /// envío por verificar y que la persona haya aceptado los precios que cambiaron.
    /// </summary>
    public static MotivoBloqueo EvaluarEnvio(CarritoState carrito, MesaState mesa, RevalidacionCartaState carta, EnvioPedidoState envio)
    {
        if (envio.Pendiente is not null)
        {
            return MotivoBloqueo.EnvioEnVerificacion;
        }

        var motivo = Evaluar(carrito, mesa, carta);
        if (motivo != MotivoBloqueo.Ninguno)
        {
            return motivo;
        }

        return carrito.TieneCambiosDePrecio ? MotivoBloqueo.CambiosDePrecioSinConfirmar : MotivoBloqueo.Ninguno;
    }

    /// <summary>Confirma la demo solo si no hay ningún bloqueo. Si lo hay, el carrito queda intacto.</summary>
    public static PedidoDemo? ConfirmarDemo(CarritoState carrito, MesaState mesa, RevalidacionCartaState carta)
        => Evaluar(carrito, mesa, carta) == MotivoBloqueo.Ninguno ? carrito.ConfirmarDemo(mesa.Contexto?.Numero) : null;

    /// <summary>Texto para el usuario. Vacío cuando no hay bloqueo.</summary>
    public static string Mensaje(MotivoBloqueo motivo) => motivo switch
    {
        MotivoBloqueo.SinMesa or MotivoBloqueo.SesionVencida => MensajesQr.EnvioBloqueado,
        MotivoBloqueo.CarritoVacio => "Agrega al menos un producto para confirmar.",
        MotivoBloqueo.CarritoPendienteDeValidar => "Tienes un carrito de una visita anterior, sin mesa. Elige si lo usas en esta mesa o empiezas uno nuevo.",
        MotivoBloqueo.CartaSinRevalidar => "Revisando la carta y los precios…",
        MotivoBloqueo.SinConexion => "No pudimos revisar la carta por un problema de conexión. Tu carrito se conserva; reintenta para poder confirmar.",
        MotivoBloqueo.RestauranteNoDisponible => "El restaurante no está recibiendo pedidos en este momento. Tu carrito se conserva.",
        MotivoBloqueo.ProductosNoDisponibles => "Algún plato de tu pedido ya no está disponible. Retíralo (el resto de tu pedido se conserva) o elige otro plato de la carta.",
        MotivoBloqueo.MedioPagoNoHabilitado => "Elige un medio de pago disponible.",
        MotivoBloqueo.CambiosDePrecioSinConfirmar => "Cambió el precio de algún plato. Revisa el precio anterior y el nuevo y acéptalos para confirmar.",
        MotivoBloqueo.EnvioEnVerificacion => EnvioPedidoState.MensajeVerificando,
        MotivoBloqueo.AlmacenNoDisponible => EnvioPedidoState.MensajeSinRespaldo,
        MotivoBloqueo.ContextoCambiado => EnvioPedidoState.MensajeOtraAtencion,
        _ => "",
    };
}
