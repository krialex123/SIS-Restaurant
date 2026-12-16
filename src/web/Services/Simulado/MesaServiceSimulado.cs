using SisRestaurant.Web.Models;

namespace SisRestaurant.Web.Services;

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

    private const string SalonCentro = "Salón principal";
    private const string SalonNorte = "Terraza";

    private sealed record MesaDemo(SedeDemo Sede, string Salon, int Numero)
    {
        public Guid MesaId => Guid.Parse($"0e5a000{(Sede == SedesDemo.Centro ? 1 : 2)}-0000-4000-8000-{Numero:D12}");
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
    };

    public static IReadOnlyList<AccesoDemo> Accesos { get; } =
    [
        .. Mesas.Where(m => m.Key != TokenSesionCorta)
            .Select(m => new AccesoDemo(m.Key, $"Mesa {m.Value.Numero:D2}", $"{m.Value.Sede.Nombre} · {m.Value.Salon}")),
        new(TokenSesionCorta, "Sesión de 1 min", "Casos de prueba"),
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
            _reloj.GetUtcNow() + duracion);
    }
}
