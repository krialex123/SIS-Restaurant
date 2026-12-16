using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

/// <summary>Caso de prueba del envío de pedidos SIMULADO (entrega 2). Lo decide la mesa, como lo haría el servidor.</summary>
public enum EscenarioPedidoDemo
{
    Normal,

    /// <summary>El pedido se registra, pero la respuesta «se pierde» en el primer intento (envío incierto).</summary>
    EnvioIncierto,

    /// <summary>Caja rechaza el pedido poco después de recibirlo.</summary>
    CajaRechaza,

    /// <summary>Al enviar, cambia el precio de un plato y se agota otro (si hay dos o más).</summary>
    CambiaPrecio,
}

/// <summary>Un QR de prueba que se muestra en la pantalla de inicio de la demo.</summary>
public sealed record AccesoDemo(string Token, string Etiqueta, string Grupo);

/// <summary>
/// Adaptador SIMULADO de la validación del QR. Reemplaza a POST /api/v1/public/mesa/validar, que todavía
/// NO existe en la API (propuesta pendiente de acordar con Alexander). Tokens ficticios:
/// <list type="bullet">
/// <item>demo-m01 … demo-m05: Sede Centro, Salón principal (se conservan los de la Fase 1).</item>
/// <item>norte-m02, norte-m05: Sede Norte, Terraza (otra «mesa 5» con otros precios).</item>
/// <item>demo-vence-pronto: Sede Centro, mesa 4, sesión de 1 minuto para probar el vencimiento.</item>
/// <item>demo-revocado, demo-vencido, demo-sin-conexion: errores.</item>
/// <item>demo-envio-incierto (mesa 6), demo-caja-rechaza (mesa 7), demo-cambia-precio (mesa 8): Sede Centro, casos
/// de prueba del envío de pedidos (ver <see cref="EscenarioPedidoDemo"/>).</item>
/// </list>
/// </summary>
public sealed class MesaServiceSimulado(TimeProvider? reloj = null, TimeSpan? duracionSesion = null) : IMesaService
{
    public static readonly TimeSpan DuracionPorDefecto = TimeSpan.FromHours(2);
    public static readonly TimeSpan DuracionSesionCorta = TimeSpan.FromMinutes(1);

    public const string TokenRevocado = "demo-revocado";
    public const string TokenVencido = "demo-vencido";
    public const string TokenSinConexion = "demo-sin-conexion";
    public const string TokenSesionCorta = "demo-vence-pronto";
    public const string TokenEnvioIncierto = "demo-envio-incierto";
    public const string TokenCajaRechaza = "demo-caja-rechaza";
    public const string TokenCambiaPrecio = "demo-cambia-precio";

    private const string SalonCentro = "Salón principal";
    private const string SalonNorte = "Terraza";

    private sealed record MesaDemo(SedeDemo Sede, string Salon, int Numero)
    {
        public Guid MesaId => Guid.Parse($"0e5a000{(Sede == SedesDemo.Centro ? 1 : 2)}-0000-4000-8000-{Numero:D12}");

        /// <summary>SIMULADO: una atención abierta por mesa. El servidor real abriría y cerraría la sesión de mesa.</summary>
        public Guid SesionMesaId => Guid.Parse($"5e510000-000{(Sede == SedesDemo.Centro ? 1 : 2)}-4000-8000-{Numero:D12}");
    }

    private static readonly Dictionary<string, MesaDemo> Mesas = new(StringComparer.Ordinal)
    {
        ["demo-m01"] = new(SedesDemo.Centro, SalonCentro, 1),
        ["demo-m02"] = new(SedesDemo.Centro, SalonCentro, 2),
        ["demo-m03"] = new(SedesDemo.Centro, SalonCentro, 3),
        ["demo-m04"] = new(SedesDemo.Centro, SalonCentro, 4),
        ["demo-m05"] = new(SedesDemo.Centro, SalonCentro, 5),
        ["norte-m02"] = new(SedesDemo.Norte, SalonNorte, 2),
        ["norte-m05"] = new(SedesDemo.Norte, SalonNorte, 5),
        [TokenSesionCorta] = new(SedesDemo.Centro, SalonCentro, 4),
        [TokenEnvioIncierto] = new(SedesDemo.Centro, SalonCentro, 6),
        [TokenCajaRechaza] = new(SedesDemo.Centro, SalonCentro, 7),
        [TokenCambiaPrecio] = new(SedesDemo.Centro, SalonCentro, 8),
    };

    private static readonly HashSet<string> TokensDePrueba =
        [TokenSesionCorta, TokenEnvioIncierto, TokenCajaRechaza, TokenCambiaPrecio];

    /// <summary>Caso de prueba del envío según la mesa (lo usa <see cref="PedidoServiceSimulado"/>).</summary>
    public static EscenarioPedidoDemo EscenarioDe(Guid mesaId)
    {
        foreach (var (token, mesa) in Mesas)
        {
            if (mesa.MesaId == mesaId)
            {
                return token switch
                {
                    TokenEnvioIncierto => EscenarioPedidoDemo.EnvioIncierto,
                    TokenCajaRechaza => EscenarioPedidoDemo.CajaRechaza,
                    TokenCambiaPrecio => EscenarioPedidoDemo.CambiaPrecio,
                    _ => EscenarioPedidoDemo.Normal,
                };
            }
        }

        return EscenarioPedidoDemo.Normal;
    }

    public static IReadOnlyList<AccesoDemo> Accesos { get; } =
    [
        .. Mesas.Where(m => !TokensDePrueba.Contains(m.Key))
            .Select(m => new AccesoDemo(m.Key, $"Mesa {m.Value.Numero:D2}", $"{m.Value.Sede.Nombre} · {m.Value.Salon}")),
        new(TokenSesionCorta, "Sesión de 1 min", "Casos de prueba"),
        new(TokenEnvioIncierto, "Envío incierto (mesa 06)", "Casos de prueba · pedidos"),
        new(TokenCajaRechaza, "Caja rechaza (mesa 07)", "Casos de prueba · pedidos"),
        new(TokenCambiaPrecio, "Cambia precio (mesa 08)", "Casos de prueba · pedidos"),
        new(TokenRevocado, "QR revocado", "Casos de prueba"),
        new(TokenVencido, "Sesión vencida", "Casos de prueba"),
        new(TokenSinConexion, "Sin conexión", "Casos de prueba"),
        new("qr-desconocido", "QR inválido", "Casos de prueba"),
    ];

    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;
    private readonly TimeSpan _duracion = duracionSesion is { } d && d > TimeSpan.Zero ? d : DuracionPorDefecto;

    public Task<ResultadoValidacionMesa> ValidarAsync(string? token, CancellationToken ct = default)
    {
        var limpio = token?.Trim().ToLowerInvariant() ?? "";
        var resultado = limpio switch
        {
            TokenRevocado => ResultadoValidacionMesa.Error(EstadoQr.Revocado),
            TokenVencido => ResultadoValidacionMesa.Error(EstadoQr.Vencido),
            TokenSinConexion => ResultadoValidacionMesa.Error(EstadoQr.SinConexion),
            _ when Mesas.TryGetValue(limpio, out var mesa) => ResultadoValidacionMesa.Valido(Crear(limpio, mesa)),
            _ => ResultadoValidacionMesa.Error(EstadoQr.Invalido),
        };
        return Task.FromResult(resultado);
    }

    private ContextoMesa Crear(string token, MesaDemo mesa)
    {
        var duracion = token == TokenSesionCorta ? DuracionSesionCorta : _duracion;
        return new ContextoMesa(token, mesa.Sede.Id, mesa.Sede.Nombre, mesa.MesaId, mesa.Salon, mesa.Numero,
            _reloj.GetUtcNow() + duracion, mesa.SesionMesaId);
    }
}
