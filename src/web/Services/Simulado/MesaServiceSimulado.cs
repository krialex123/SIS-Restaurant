using System.Text.Json;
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

/// <summary>Salón ficticio de una sede.</summary>
public sealed record SalonDemo(Guid Id, string Nombre, int Indice);

/// <summary>
/// Adaptador SIMULADO de la validación del QR y de las sesiones de atención. Reemplaza a POST /api/v1/public/mesa/validar
/// y la gestión de sesiones en modo simulado (en main ya existen POST /api/v1/public/mesa/validar y POST /api/v1/public/mesa/sesion; la integración web-API queda pendiente).
/// <para>Reglas que respeta (revisión del PR #32):</para>
/// <list type="bullet">
/// <item>La mesa tiene identidad permanente (sede + salón + mesa) y, a lo sumo, UNA atención abierta (<c>SesionMesaId</c>).</item>
/// <item>Cada celular que escanea el QR durante esa atención recibe su propio <c>SesionComensalId</c>; volver a escanear desde
/// el mismo celular conserva el comensal.</item>
/// <item>El POS puede cerrar la atención (<see cref="CerrarAtencionAsync"/>): el siguiente escaneo abre otra sesión y nada
/// de la anterior se hereda. También se puede revocar el QR (<see cref="RevocarQrAsync"/>).</item>
/// <item>Antes de registrar un pedido se verifica que la sesión enviada sea la vigente (<see cref="VerificarSesionAsync"/>).</item>
/// </list>
/// Tokens ficticios:
/// <list type="bullet">
/// <item>demo-m01 … demo-m05: Sede Centro, Salón principal. demo-terraza-m05: Sede Centro, Terraza (otra «mesa 5» en la misma sede).</item>
/// <item>norte-m02, norte-m05: Sede Norte, Terraza (otra «mesa 5» en otra sede, con otros precios).</item>
/// <item>demo-vence-pronto: Sede Centro, mesa 4, sesión de 1 minuto para probar el vencimiento.</item>
/// <item>demo-revocado, demo-vencido, demo-sin-conexion: errores.</item>
/// <item>demo-envio-incierto (mesa 6), demo-caja-rechaza (mesa 7), demo-cambia-precio (mesa 8): casos de prueba de pedidos.</item>
/// </list>
/// El estado del «servidor» (atenciones, comensales, QR revocados) se guarda en sessionStorage cuando se pasa un almacén.
/// </summary>
public sealed class MesaServiceSimulado(TimeProvider? reloj = null, TimeSpan? duracionSesion = null, ISesionAlmacen? almacen = null)
    : IMesaService
{
    public static readonly TimeSpan DuracionPorDefecto = TimeSpan.FromHours(2);
    public static readonly TimeSpan DuracionSesionCorta = TimeSpan.FromMinutes(1);

    public const string ClaveEstado = "sisweb.demo.sesiones-mesa";

    public const string TokenRevocado = "demo-revocado";
    public const string TokenVencido = "demo-vencido";
    public const string TokenSinConexion = "demo-sin-conexion";
    public const string TokenSesionCorta = "demo-vence-pronto";
    public const string TokenEnvioIncierto = "demo-envio-incierto";
    public const string TokenCajaRechaza = "demo-caja-rechaza";
    public const string TokenCambiaPrecio = "demo-cambia-precio";
    public const string TokenTerrazaCentro = "demo-terraza-m05";

    public static readonly SalonDemo SalonPrincipalCentro = new(Guid.Parse("5a100000-0001-4000-8000-000000000001"), "Salón principal", 0);
    public static readonly SalonDemo TerrazaCentro = new(Guid.Parse("5a100000-0001-4000-8000-000000000002"), "Terraza", 1);
    public static readonly SalonDemo TerrazaNorte = new(Guid.Parse("5a100000-0002-4000-8000-000000000001"), "Terraza", 0);

    private sealed record MesaDemo(SedeDemo Sede, SalonDemo Salon, int Numero)
    {
        private int IndiceSede => Sede == SedesDemo.Centro ? 1 : 2;

        /// <summary>Identidad permanente. Se conservan los ids de la entrega 1 para el primer salón de cada sede.</summary>
        public Guid MesaId => Guid.Parse($"0e5a000{IndiceSede}-000{Salon.Indice}-4000-8000-{Numero:D12}");

        /// <summary>Primera atención de la mesa (id estable para la demo). Las siguientes atenciones usan ids nuevos.</summary>
        public Guid SesionInicial => Guid.Parse($"5e51000{Salon.Indice}-000{IndiceSede}-4000-8000-{Numero:D12}");

        public string ClaveMesa => $"{Sede.Id:N}:{Salon.Id:N}:{MesaId:N}";
    }

    private static readonly Dictionary<string, MesaDemo> Mesas = new(StringComparer.Ordinal)
    {
        ["demo-m01"] = new(SedesDemo.Centro, SalonPrincipalCentro, 1),
        ["demo-m02"] = new(SedesDemo.Centro, SalonPrincipalCentro, 2),
        ["demo-m03"] = new(SedesDemo.Centro, SalonPrincipalCentro, 3),
        ["demo-m04"] = new(SedesDemo.Centro, SalonPrincipalCentro, 4),
        ["demo-m05"] = new(SedesDemo.Centro, SalonPrincipalCentro, 5),
        [TokenTerrazaCentro] = new(SedesDemo.Centro, TerrazaCentro, 5),
        ["norte-m02"] = new(SedesDemo.Norte, TerrazaNorte, 2),
        ["norte-m05"] = new(SedesDemo.Norte, TerrazaNorte, 5),
        [TokenSesionCorta] = new(SedesDemo.Centro, SalonPrincipalCentro, 4),
        [TokenEnvioIncierto] = new(SedesDemo.Centro, SalonPrincipalCentro, 6),
        [TokenCajaRechaza] = new(SedesDemo.Centro, SalonPrincipalCentro, 7),
        [TokenCambiaPrecio] = new(SedesDemo.Centro, SalonPrincipalCentro, 8),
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
            .Select(m => new AccesoDemo(m.Key, $"Mesa {m.Value.Numero:D2}", $"{m.Value.Sede.Nombre} · {m.Value.Salon.Nombre}")),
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
    private EstadoServidor? _estado;

    public async Task<ResultadoValidacionMesa> ValidarAsync(string? token, IdentidadComensal? anterior = null, CancellationToken ct = default)
    {
        var limpio = Limpiar(token);
        switch (limpio)
        {
            case TokenSinConexion:
                return ResultadoValidacionMesa.Error(EstadoQr.SinConexion);
            case TokenVencido:
                return ResultadoValidacionMesa.Error(EstadoQr.Vencido);
            case TokenRevocado:
                return ResultadoValidacionMesa.Error(EstadoQr.Revocado);
        }

        if (!Mesas.TryGetValue(limpio, out var mesa))
        {
            return ResultadoValidacionMesa.Error(EstadoQr.Invalido);
        }

        var estado = await CargarAsync();
        if (estado.TokensRevocados.Contains(limpio))
        {
            return ResultadoValidacionMesa.Error(EstadoQr.Revocado);
        }

        var sesion = ObtenerOAbrir(estado, mesa);

        // Mismo celular y misma atención: se conserva el comensal. Otra atención (o primer escaneo): comensal nuevo.
        var comensal = anterior is { } previo && previo.SesionMesaId == sesion.SesionMesaId && previo.SesionComensalId != Guid.Empty
            ? previo.SesionComensalId
            : Guid.NewGuid();
        if (!sesion.Comensales.Contains(comensal))
        {
            sesion.Comensales.Add(comensal);
        }

        await GuardarAsync();
        var duracion = limpio == TokenSesionCorta ? DuracionSesionCorta : _duracion;
        return ResultadoValidacionMesa.Valido(new ContextoMesa(limpio, mesa.Sede.Id, mesa.Sede.Nombre, mesa.MesaId, mesa.Salon.Nombre,
            mesa.Numero, _reloj.GetUtcNow() + duracion, sesion.SesionMesaId, mesa.Salon.Id, comensal));
    }

    public async Task<EstadoSesionMesa> VerificarSesionAsync(ContextoMesa contexto, Guid sesionComensalId, CancellationToken ct = default)
    {
        var limpio = Limpiar(contexto.Token);
        var estado = await CargarAsync();
        if (limpio == TokenRevocado || estado.TokensRevocados.Contains(limpio))
        {
            return EstadoSesionMesa.QrRevocado;
        }

        if (!Mesas.TryGetValue(limpio, out var mesa) || mesa.MesaId != contexto.MesaId || mesa.Sede.Id != contexto.SucursalId
            || (contexto.SalonId != Guid.Empty && contexto.SalonId != mesa.Salon.Id))
        {
            return EstadoSesionMesa.OtraMesa;
        }

        if (contexto.SesionMesaId is not { } sesionMesa || sesionMesa == Guid.Empty || sesionComensalId == Guid.Empty)
        {
            return EstadoSesionMesa.SinSesion;
        }

        if (!contexto.Vigente(_reloj.GetUtcNow()))
        {
            return EstadoSesionMesa.Vencida;
        }

        var activa = ObtenerOAbrir(estado, mesa);
        if (activa.SesionMesaId != sesionMesa)
        {
            return estado.Cerradas.Contains(sesionMesa) ? EstadoSesionMesa.AtencionCerrada : EstadoSesionMesa.OtraMesa;
        }

        return activa.Comensales.Contains(sesionComensalId) ? EstadoSesionMesa.Vigente : EstadoSesionMesa.ComensalNoRegistrado;
    }

    /// <summary>
    /// SIMULA el cierre de la atención desde el POS (por ejemplo, al cobrar la mesa completa). El siguiente escaneo del QR
    /// abre una atención nueva con otro <c>SesionMesaId</c>. Devuelve la sesión cerrada o null si no había ninguna abierta.
    /// </summary>
    public async Task<Guid?> CerrarAtencionAsync(Guid sucursalId, Guid mesaId)
    {
        var estado = await CargarAsync();
        var mesa = Mesas.Values.FirstOrDefault(m => m.Sede.Id == sucursalId && m.MesaId == mesaId);
        if (mesa is null || !estado.Sesiones.Remove(mesa.ClaveMesa, out var sesion))
        {
            return null;
        }

        estado.Cerradas.Add(sesion.SesionMesaId);
        await GuardarAsync();
        return sesion.SesionMesaId;
    }

    /// <summary>SIMULA que el personal revoca el QR de una mesa (por ejemplo, porque se reemplazó el código impreso).</summary>
    public async Task RevocarQrAsync(string token)
    {
        var estado = await CargarAsync();
        if (estado.TokensRevocados.Add(Limpiar(token)))
        {
            await GuardarAsync();
        }
    }

    /// <summary>SIMULA la reactivación del QR (para repetir la demo).</summary>
    public async Task RestablecerQrAsync(string token)
    {
        var estado = await CargarAsync();
        if (estado.TokensRevocados.Remove(Limpiar(token)))
        {
            await GuardarAsync();
        }
    }

    /// <summary>Comensales unidos a la atención vigente de la mesa (para la pantalla de simulación del local).</summary>
    public async Task<int> ComensalesDeAtencionAsync(ContextoMesa contexto)
    {
        var estado = await CargarAsync();
        var sesion = estado.Sesiones.Values.FirstOrDefault(s => s.SesionMesaId == contexto.SesionMesaId);
        return sesion?.Comensales.Count ?? 0;
    }

    /// <summary>Número de atención de la mesa (1 = primera atención de la demo).</summary>
    public async Task<int> NumeroDeAtencionAsync(ContextoMesa contexto)
    {
        var estado = await CargarAsync();
        var sesion = estado.Sesiones.Values.FirstOrDefault(s => s.SesionMesaId == contexto.SesionMesaId);
        return sesion?.Numero ?? 0;
    }

    private SesionDemo ObtenerOAbrir(EstadoServidor estado, MesaDemo mesa)
    {
        if (estado.Sesiones.TryGetValue(mesa.ClaveMesa, out var sesion))
        {
            return sesion;
        }

        var numero = estado.Atenciones.TryGetValue(mesa.ClaveMesa, out var previas) ? previas + 1 : 1;
        estado.Atenciones[mesa.ClaveMesa] = numero;
        sesion = new SesionDemo
        {
            SesionMesaId = numero == 1 ? mesa.SesionInicial : Guid.NewGuid(),
            AbiertaUtc = _reloj.GetUtcNow(),
            Numero = numero,
        };
        estado.Sesiones[mesa.ClaveMesa] = sesion;
        return sesion;
    }

    private static string Limpiar(string? token) => token?.Trim().ToLowerInvariant() ?? "";

    private async Task<EstadoServidor> CargarAsync()
    {
        if (_estado is not null)
        {
            return _estado;
        }

        _estado = new EstadoServidor();
        if (almacen is null)
        {
            return _estado;
        }

        var (ok, json) = await almacen.IntentarLeerAsync(ClaveEstado);
        if (ok && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                _estado = JsonSerializer.Deserialize<EstadoServidor>(json) ?? new EstadoServidor();
            }
            catch (JsonException)
            {
                _estado = new EstadoServidor();
            }
        }

        return _estado;
    }

    private async Task GuardarAsync()
    {
        if (almacen is not null && _estado is not null)
        {
            // Simulación del servidor: si el navegador no deja guardar, sigue en memoria mientras la pestaña esté abierta.
            await almacen.IntentarGuardarAsync(ClaveEstado, JsonSerializer.Serialize(_estado));
        }
    }

    private sealed class SesionDemo
    {
        public Guid SesionMesaId { get; set; }

        public DateTimeOffset AbiertaUtc { get; set; }

        public int Numero { get; set; }

        public List<Guid> Comensales { get; set; } = [];
    }

    private sealed class EstadoServidor
    {
        /// <summary>Atención abierta por mesa (clave: sede + salón + mesa).</summary>
        public Dictionary<string, SesionDemo> Sesiones { get; set; } = [];

        /// <summary>Atenciones ya cerradas por el POS.</summary>
        public HashSet<Guid> Cerradas { get; set; } = [];

        public HashSet<string> TokensRevocados { get; set; } = [];

        /// <summary>Cantidad de atenciones abiertas por mesa (para numerarlas).</summary>
        public Dictionary<string, int> Atenciones { get; set; } = [];
    }
}
