using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>Almacén del navegador que puede fallar como sessionStorage (modo privado, almacenamiento bloqueado o cuota llena).</summary>
internal sealed class AlmacenFallible(SesionAlmacenMemoria interno) : ISesionAlmacen
{
    public SesionAlmacenMemoria Interno => interno;

    public bool FallarLecturas { get; set; }

    public bool FallarEscrituras { get; set; }

    public Func<string, bool>? FallarLecturaSi { get; set; }

    public Func<string, bool>? FallarEscrituraSi { get; set; }

    public Task<string?> LeerAsync(string clave)
        => FallarLecturas || FallarLecturaSi?.Invoke(clave) == true
            ? throw new AlmacenSesionException("SecurityError: sessionStorage no disponible (prueba)")
            : interno.LeerAsync(clave);

    public Task GuardarAsync(string clave, string valor)
        => FallarEscrituras || FallarEscrituraSi?.Invoke(clave) == true
            ? throw new AlmacenSesionException("QuotaExceededError (prueba)")
            : interno.GuardarAsync(clave, valor);

    public Task EliminarAsync(string clave)
        => FallarEscrituras || FallarEscrituraSi?.Invoke(clave) == true
            ? throw new AlmacenSesionException("SecurityError (prueba)")
            : interno.EliminarAsync(clave);
}

/// <summary>
/// El «backend» simulado de un local (QR y sesiones de mesa, carta con bloqueos, pedidos y cobros), compartido por varios
/// celulares. Cada celular tiene su propio sessionStorage, como en la realidad.
/// </summary>
internal sealed class LocalSimulado
{
    public static readonly TimeSpan Paso = TimeSpan.FromSeconds(15);

    public LocalSimulado(DateTimeOffset? inicio = null, ConfiguracionDiaOperativo? diaOperativo = null)
    {
        // 17/12/2026 15:00 en Lima (UTC-5).
        Reloj = new RelojFalso(inicio ?? new DateTimeOffset(2026, 12, 17, 20, 0, 0, TimeSpan.Zero));
        Ajustes = new AjustesCartaDemo(AlmacenServidor);
        Bloqueos = new BloqueosProductoDemo(AlmacenServidor, Reloj, diaOperativo);
        Catalogo = new CatalogoConmutable(new CatalogoServiceSimulado(Soporte.Cliente(Soporte.ServidorDemo()), null, Ajustes, Bloqueos));
        Mesas = new MesaServiceSimulado(Reloj, null, AlmacenServidor);
        AlmacenPedidosFallible = new AlmacenFallible(AlmacenServidor);
        Servidor = new PedidoServiceSimulado(AlmacenPedidosFallible, Catalogo, Mesas, Reloj, Paso, Ajustes);
    }

    public SesionAlmacenMemoria AlmacenServidor { get; } = new();
    public AlmacenFallible AlmacenPedidosFallible { get; }
    public RelojFalso Reloj { get; }
    public AjustesCartaDemo Ajustes { get; }
    public BloqueosProductoDemo Bloqueos { get; }
    public CatalogoConmutable Catalogo { get; }
    public MesaServiceSimulado Mesas { get; }
    public PedidoServiceSimulado Servidor { get; }

    public Task<Celular> CelularAsync(string token = "demo-m05", AlmacenLocalMemoria? almacenLocal = null, bool nuevaIdentidad = false)
        => Celular.CrearAsync(this, token, almacenLocal, nuevaIdentidad);

    public Task<int> PedidosEnServidorAsync() => Servidor.ContarAsync();

    public Task<ResultadoCobro> CobrarAsync(ContextoMesa contexto, ModalidadPago modalidad, IReadOnlyList<Guid>? pedidos = null,
        Guid? comensal = null, string? clave = null)
        => Servidor.RegistrarCobroAsync(new SolicitudCobro(contexto.SucursalId, contexto.MesaId, contexto.SesionMesaId!.Value, modalidad,
            pedidos ?? [], comensal), clave ?? Guid.NewGuid().ToString());

    public async Task<PedidoDto> PedidoAsync(Celular dueño, Guid id) => (await Servidor.ConsultarAsync(dueño.Contexto,
        dueño.Contexto.SesionComensalId!.Value, id))!;
}

/// <summary>Un celular con la web abierta: su propio sessionStorage, carrito, mesa, envío y monitor de disponibilidad.</summary>
internal sealed class Celular
{
    private Celular(LocalSimulado local, AlmacenFallible? almacen, AlmacenLocalMemoria? almacenLocal)
    {
        Local = local;
        Almacen = almacen ?? new AlmacenFallible(new SesionAlmacenMemoria());
        AlmacenLocal = almacenLocal ?? new AlmacenLocalMemoria();
        Pedidos = new PedidoServiceEspia(local.Servidor, Almacen);
        Carrito = new CarritoState(Almacen);
        Mesa = new MesaState(Almacen, local.Reloj, AlmacenLocal);
        Revalidacion = new RevalidacionCartaState(local.Catalogo, Carrito);
        Envio = new EnvioPedidoState(Almacen, Pedidos, Carrito, Mesa, Revalidacion, local.Reloj, AlmacenLocal);
        Monitor = new MonitorDisponibilidad(Revalidacion, Carrito, TimeSpan.FromHours(6), local.Bloqueos, local.Reloj);
    }

    public LocalSimulado Local { get; }
    public AlmacenFallible Almacen { get; }
    public AlmacenLocalMemoria AlmacenLocal { get; }
    public PedidoServiceEspia Pedidos { get; }
    public CarritoState Carrito { get; }
    public MesaState Mesa { get; }
    public RevalidacionCartaState Revalidacion { get; }
    public EnvioPedidoState Envio { get; }
    public MonitorDisponibilidad Monitor { get; }
    public ContextoMesa Contexto => Mesa.Contexto!;

    public static async Task<Celular> CrearAsync(LocalSimulado local, string token, AlmacenLocalMemoria? almacenLocal = null, bool nuevaIdentidad = false)
    {
        var celular = new Celular(local, null, almacenLocal);
        await celular.IniciarAsync();
        if (nuevaIdentidad)
        {
            var contexto = (await local.Mesas.ValidarAsync(token, null)).Contexto!;
            await celular.Mesa.EstablecerAsync(contexto);
            celular.Carrito.AsignarMesa(contexto.Clave, contexto.SesionComensalId);
            await celular.Revalidacion.RevalidarAsync(contexto.SucursalId);
            celular.Monitor.Iniciar(contexto.SucursalId);
        }
        else
        {
            await celular.EscanearAsync(token);
        }

        return celular;
    }

    /// <summary>Cierra la pestaña (borra sessionStorage) y reabre conservando localStorage con una identidad específica vigente.</summary>
    public async Task<Celular> CerrarYReabrirConIdentidadAsync(string token, IdentidadComensal identidad)
    {
        var celular = new Celular(Local, new AlmacenFallible(new SesionAlmacenMemoria()), AlmacenLocal);
        await celular.IniciarAsync();
        var contexto = (await Local.Mesas.ValidarAsync(token, identidad)).Contexto!;
        await celular.Mesa.EstablecerAsync(contexto);
        celular.Carrito.AsignarMesa(contexto.Clave, contexto.SesionComensalId);
        await celular.Revalidacion.RevalidarAsync(contexto.SucursalId);
        celular.Monitor.Iniciar(contexto.SucursalId);
        return celular;
    }

    /// <summary>Recargar la página (F5): se conserva sessionStorage y localStorage, objetos nuevos. Como MainLayout.</summary>
    public async Task<Celular> RecargarAsync()
    {
        var celular = new Celular(Local, Almacen, AlmacenLocal);
        await celular.IniciarAsync();
        if (celular.Mesa.Contexto is { } mesa)
        {
            celular.Carrito.AsignarMesa(mesa.Clave, mesa.SesionComensalId);
            await celular.Revalidacion.RevalidarAsync(mesa.SucursalId);
            celular.Monitor.Iniciar(mesa.SucursalId);
        }

        return celular;
    }

    /// <summary>
    /// Cierre completo de pestaña o navegador y reapertura: sessionStorage se PIERDE por completo; solo puede sobrevivir
    /// localStorage (si no se borró). Al volver a escanear el QR se restaura la identidad si la atención sigue abierta.
    /// </summary>
    public async Task<Celular> CerrarYReabrirNavegadorAsync(string? tokenReescaneado = null, bool conservarLocalStorage = true)
    {
        var nuevoSession = new AlmacenFallible(new SesionAlmacenMemoria());
        var localStorage = conservarLocalStorage ? AlmacenLocal : new AlmacenLocalMemoria();
        var celular = new Celular(Local, nuevoSession, localStorage);
        await celular.IniciarAsync();
        if (!string.IsNullOrWhiteSpace(tokenReescaneado))
        {
            await celular.EscanearAsync(tokenReescaneado);
        }

        return celular;
    }

    /// <summary>Simula page.close() en modo simulado: se borra TODO sessionStorage (cliente y servidor simulado) y solo sobrevive localStorage.</summary>
    public async Task<Celular> CerrarPestanaEnSimulacionAsync(LocalSimulado nuevoServidorVacio, string tokenReescaneado)
    {
        var celular = new Celular(nuevoServidorVacio, new AlmacenFallible(new SesionAlmacenMemoria()), AlmacenLocal);
        await celular.IniciarAsync();
        await celular.EscanearAsync(tokenReescaneado);
        return celular;
    }

    /// <summary>Como PaginaMesa: valida el QR enviando la identidad anterior de esa mesa y asigna el carrito.</summary>
    public async Task EscanearAsync(string token)
    {
        var contexto = (await Local.Mesas.ValidarAsync(token, Mesa.IdentidadPara(token))).Contexto!;
        Carrito.AsignarMesa(contexto.Clave, contexto.SesionComensalId);
        await Mesa.EstablecerAsync(contexto);
        await Revalidacion.RevalidarAsync(contexto.SucursalId);
        Monitor.Iniciar(contexto.SucursalId);
    }

    public ProductoDto Producto(string nombre) => Revalidacion.Carta!.Productos.First(p => p.Nombre == nombre);

    public void Agregar(string nombre, int cantidad = 1) => Assert.Equal(ResultadoAgregar.Agregado, Carrito.Agregar(Producto(nombre), cantidad));

    public async Task<PedidoDto> PedirAsync(params string[] platos)
    {
        foreach (var plato in platos)
        {
            Agregar(plato);
        }

        var r = await Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
        return r.Pedido!;
    }

    private async Task IniciarAsync()
    {
        await Mesa.InicializarAsync();
        await Carrito.InicializarAsync();
        await Envio.InicializarAsync();
    }
}

/// <summary>Revisión técnica del PR #32 · 1. Sesiones y mesas (escenarios 1 a 7).</summary>
public class RevisionPr32SesionesTests
{
    [Fact]
    public async Task Escenario01_CuatroComensales_PedidosIndependientesDesdeLaMismaMesa()
    {
        var local = new LocalSimulado();
        var platos = new[] { "Lomo saltado", "Ceviche clásico", "Arroz chaufa", "Chicha morada" };
        var celulares = new List<Celular>();
        foreach (var _ in platos)
        {
            celulares.Add(await local.CelularAsync("demo-m05"));
        }

        // Misma atención (SesionMesaId) y un comensal distinto por celular.
        Assert.Single(celulares.Select(c => c.Contexto.SesionMesaId).Distinct());
        Assert.Equal(4, celulares.Select(c => c.Contexto.SesionComensalId).Distinct().Count());

        // Cada uno tiene su propio carrito.
        for (var i = 0; i < 4; i++)
        {
            celulares[i].Agregar(platos[i]);
        }

        Assert.All(celulares, c => Assert.Single(c.Carrito.Items));
        Assert.Equal(4, celulares.Select(c => c.Carrito.Items[0].Producto.Nombre).Distinct().Count());

        var pedidos = new List<PedidoDto>();
        foreach (var c in celulares)
        {
            var r = await c.Envio.ConfirmarAsync();
            Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
            pedidos.Add(r.Pedido!);
        }

        Assert.Equal(4, await local.PedidosEnServidorAsync());
        Assert.Equal(4, (await local.Servidor.PedidosDeAtencionAsync(celulares[0].Contexto.SucursalId, celulares[0].Contexto.MesaId,
            celulares[0].Contexto.SesionMesaId!.Value)).Count);
        for (var i = 0; i < 4; i++)
        {
            var propios = await celulares[i].Envio.ListarAsync();
            Assert.Equal(pedidos[i].Id, Assert.Single(propios.Pedidos).Id); // cada uno ve solo el suyo
            Assert.Equal(platos[i], Assert.Single(pedidos[i].Lineas).Nombre);
            Assert.Single(celulares[i].Envio.PedidosDe(celulares[i].Contexto.Clave));
            Assert.Equal(EstadoConsulta.NoEncontrado, (await celulares[i].Envio.ConsultarAsync(pedidos[(i + 1) % 4].Id)).Estado);
        }
    }

    [Fact]
    public async Task Escenario02_UnMismoComensal_RealizaMultiplesPedidosYRondas()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");

        var ronda1 = await c.PedirAsync("Causa limeña");
        var ronda2 = await c.PedirAsync("Lomo saltado", "Chicha morada");
        local.Reloj.Avanzar(LocalSimulado.Paso * 3);
        var ronda3 = await c.PedirAsync("Suspiro limeño");

        Assert.Equal(3, new[] { ronda1.Id, ronda2.Id, ronda3.Id }.Distinct().Count());
        Assert.Equal(3, (await c.Envio.ListarAsync()).Pedidos.Count);
        Assert.Equal(3, c.Envio.PedidosDe(c.Contexto.Clave).Count);
        Assert.Equal(3, await local.PedidosEnServidorAsync());
        Assert.True(c.Carrito.Vacio);
    }

    [Fact]
    public async Task Escenario03_NuevaAtencion_NoHeredaCarritoHistorialNiEnvios()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var viejo = await c.PedirAsync("Lomo saltado");
        var anterior = c.Contexto;
        c.Agregar("Chicha morada"); // carrito a medias

        // El POS cierra la atención (por ejemplo, al cobrar la mesa completa).
        Assert.Equal(anterior.SesionMesaId, await local.Mesas.CerrarAtencionAsync(anterior.SucursalId, anterior.MesaId));
        var conSesionCerrada = await c.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.SesionInvalida, conSesionCerrada.Estado);
        Assert.Contains("atención", conSesionCerrada.Mensaje);

        await c.EscanearAsync("demo-m05"); // nueva atención en la misma mesa

        Assert.Equal(anterior.ClaveMesa, c.Contexto.ClaveMesa);
        Assert.NotEqual(anterior.SesionMesaId, c.Contexto.SesionMesaId);
        Assert.NotEqual(anterior.SesionComensalId, c.Contexto.SesionComensalId);
        Assert.True(c.Carrito.Vacio);
        Assert.Empty(c.Envio.PedidosDe(c.Contexto.Clave));
        Assert.Empty((await c.Envio.ListarAsync()).Pedidos);
        Assert.Null(c.Envio.Pendiente);
        Assert.Equal(EstadoConsulta.NoEncontrado, (await c.Envio.ConsultarAsync(viejo.Id)).Estado);

        // Otro celular que llega ahora se une a la atención nueva, no a la cerrada.
        var otro = await local.CelularAsync("demo-m05");
        Assert.Equal(c.Contexto.SesionMesaId, otro.Contexto.SesionMesaId);
        Assert.Equal(2, await local.Mesas.NumeroDeAtencionAsync(otro.Contexto));
    }

    [Fact]
    public async Task Escenario04_MesasConIgualNumero_EnDiferentesSalones()
    {
        var local = new LocalSimulado();
        var principal = await local.CelularAsync("demo-m05");
        var terraza = await local.CelularAsync(MesaServiceSimulado.TokenTerrazaCentro);

        Assert.Equal(principal.Contexto.SucursalId, terraza.Contexto.SucursalId);
        Assert.Equal(principal.Contexto.Numero, terraza.Contexto.Numero);
        Assert.NotEqual(principal.Contexto.SalonId, terraza.Contexto.SalonId);
        Assert.NotEqual(principal.Contexto.MesaId, terraza.Contexto.MesaId);
        Assert.NotEqual(principal.Contexto.ClaveMesa, terraza.Contexto.ClaveMesa);
        Assert.NotEqual(principal.Contexto.SesionMesaId, terraza.Contexto.SesionMesaId);

        var pedido = await principal.PedirAsync("Lomo saltado");
        Assert.Equal(EstadoConsulta.NoEncontrado, (await terraza.Envio.ConsultarAsync(pedido.Id)).Estado);
        Assert.Empty((await terraza.Envio.ListarAsync()).Pedidos);

        // Un celular que pasa del salón principal a la terraza empieza otro carrito.
        principal.Agregar("Chicha morada");
        await principal.EscanearAsync(MesaServiceSimulado.TokenTerrazaCentro);
        Assert.True(principal.Carrito.Vacio);
    }

    [Fact]
    public async Task Escenario05_MesasConIgualNumero_EnDiferentesSucursales()
    {
        var local = new LocalSimulado();
        var centro = await local.CelularAsync("demo-m05");
        var norte = await local.CelularAsync("norte-m05");

        Assert.NotEqual(centro.Contexto.SucursalId, norte.Contexto.SucursalId);
        Assert.Equal(5, centro.Contexto.Numero);
        Assert.Equal(5, norte.Contexto.Numero);
        Assert.NotEqual(centro.Contexto.ClaveMesa, norte.Contexto.ClaveMesa);

        var pedidoCentro = await centro.PedirAsync("Ceviche clásico");
        var pedidoNorte = await norte.PedirAsync("Ceviche clásico");

        Assert.Equal(28m, pedidoCentro.Total); // cada sede cobra su propio precio
        Assert.Equal(30m, pedidoNorte.Total);
        Assert.Equal(EstadoConsulta.NoEncontrado, (await norte.Envio.ConsultarAsync(pedidoCentro.Id)).Estado);
        Assert.Equal(EstadoConsulta.NoEncontrado, (await centro.Envio.ConsultarAsync(pedidoNorte.Id)).Estado);
    }

    [Fact]
    public async Task Escenario06_CambioDeMesaDuranteUnEnvioPendiente_NoReintentaNiMezcla()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        c.Agregar("Lomo saltado", 2);
        c.Pedidos.FallosAntesDeLlegar = 1;

        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        var pendiente = c.Envio.Pendiente!;
        var claveMesa5 = c.Contexto.ClaveComensal;

        await c.EscanearAsync("demo-m03"); // cambia de mesa con el envío sin confirmar

        Assert.Null(c.Envio.Pendiente); // no bloquea ni se mezcla con la mesa nueva
        Assert.Equal(pendiente.ClaveIdempotencia, Assert.Single(c.Envio.PendientesDeOtrasAtenciones).ClaveIdempotencia);
        Assert.True(c.Carrito.Vacio);
        var enviosAntes = c.Pedidos.Envios.Count;
        var automatico = await c.Envio.ReintentarAsync(automatico: true, claveComensal: claveMesa5);
        Assert.Equal(MotivoBloqueo.ContextoCambiado, automatico.Motivo);
        Assert.Equal(enviosAntes, c.Pedidos.Envios.Count); // no hubo reintento automático
        Assert.NotNull(await c.Almacen.Interno.LeerAsync(EnvioPedidoState.ClaveEnvioDe(pendiente.Contexto))); // se conserva aparte

        var mesa3 = await c.PedirAsync("Chicha morada");
        Assert.Equal(3, mesa3.MesaNumero);
        Assert.Equal("Chicha morada", Assert.Single(mesa3.Lineas).Nombre);

        // Al volver a la mesa 5 (misma atención y comensal) el envío reaparece y se verifica con SU contexto.
        await c.EscanearAsync("demo-m05");
        Assert.Equal(pendiente.ClaveIdempotencia, c.Envio.Pendiente!.ClaveIdempotencia);
        var recuperado = await c.Envio.ReintentarAsync(automatico: true);
        Assert.Equal(EstadoConfirmacion.Enviado, recuperado.Estado);
        Assert.Equal(5, recuperado.Pedido!.MesaNumero);
        Assert.Equal(2, await local.PedidosEnServidorAsync());
        Assert.Empty(c.Envio.PendientesDeOtrasAtenciones);
    }

    [Fact]
    public async Task Escenario07_SesionVencidaOQrRevocado_SeRechazanConMensajeClaro()
    {
        var local = new LocalSimulado();

        // QR revocado por el personal.
        var revocado = await local.CelularAsync("demo-m05");
        revocado.Agregar("Lomo saltado");
        await local.Mesas.RevocarQrAsync("demo-m05");
        var r = await revocado.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.SesionInvalida, r.Estado);
        Assert.Contains("QR ya no está activo", r.Mensaje);
        Assert.False(revocado.Carrito.Vacio);
        Assert.Null(revocado.Envio.Pendiente);
        Assert.Equal(EstadoQr.Revocado, (await local.Mesas.ValidarAsync("demo-m05")).Estado);

        // Sesión vencida: el celular no envía y el servidor tampoco la acepta.
        var vencida = await local.CelularAsync("demo-m02");
        vencida.Agregar("Chicha morada");
        local.Reloj.Avanzar(TimeSpan.FromHours(3));
        Assert.Equal(MotivoBloqueo.SesionVencida, (await vencida.Envio.ConfirmarAsync()).Motivo);
        var directo = await local.Servidor.EnviarAsync(vencida.Contexto,
            new SolicitudPedido(vencida.Contexto.SesionMesaId!.Value, vencida.Contexto.SesionComensalId!.Value, 1, MediosPago.Caja, null,
                [new LineaSolicitudPedido(vencida.Producto("Chicha morada").Id, 1, null)]), "vencida");
        Assert.Equal(EstadoEnvio.SesionInvalida, directo.Estado);
        Assert.Equal(EstadoSesionMesa.Vencida, directo.Sesion);
        Assert.Contains("venció", directo.Mensaje);
        Assert.Equal(EstadoQr.Vencido, (await local.Mesas.ValidarAsync(MesaServiceSimulado.TokenVencido)).Estado);
        Assert.Equal(0, await local.PedidosEnServidorAsync());
    }
}

/// <summary>Revisión técnica del PR #32 · 2. Pedidos y conectividad (escenarios 8 a 14).</summary>
public class RevisionPr32ConectividadTests
{
    [Fact]
    public async Task Escenario08_PerdidaDeConexionAntesDeEnviar()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        c.Agregar("Lomo saltado");

        // Sin conexión al revalidar: no se envía nada ni se crea un envío pendiente.
        local.Catalogo.SinConexion = true;
        var sinRed = await c.Envio.ConfirmarAsync();
        Assert.Equal(MotivoBloqueo.SinConexion, sinRed.Motivo);
        Assert.Empty(c.Pedidos.Envios);
        Assert.Null(c.Envio.Pendiente);
        Assert.Null(await c.Almacen.Interno.LeerAsync(EnvioPedidoState.ClaveEnvioDe(c.Contexto)));
        Assert.False(c.Carrito.Vacio);

        // Vuelve la red, pero la solicitud se corta antes de llegar: queda por verificar con la misma clave.
        local.Catalogo.SinConexion = false;
        c.Pedidos.FallosAntesDeLlegar = 1;
        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        Assert.Equal(0, await local.PedidosEnServidorAsync());
        Assert.Equal(EstadoConfirmacion.Enviado, (await c.Envio.ReintentarAsync()).Estado);
        Assert.Single(c.Pedidos.Envios.Select(e => e.Clave).Distinct());
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task Escenario09_PerdidaDeConexionDespuesDeRegistrar_SeRecuperaSinDuplicar()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Lomo saltado");

        var r = await c.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, r.Estado);
        Assert.Contains("Estamos verificando tu pedido", r.Mensaje);
        Assert.Equal(1, await local.PedidosEnServidorAsync()); // sí se registró
        var clave = c.Envio.Pendiente!.ClaveIdempotencia;

        var reintento = await c.Envio.ReintentarAsync();

        Assert.Equal(EstadoConfirmacion.Enviado, reintento.Estado);
        Assert.Contains("no se duplicó", reintento.Mensaje);
        Assert.All(c.Pedidos.Envios, e => Assert.Equal(clave, e.Clave));
        Assert.Equal(1, await local.PedidosEnServidorAsync());
        Assert.Null(c.Envio.Pendiente);
        Assert.Null(await c.Almacen.Interno.LeerAsync(EnvioPedidoState.ClaveEnvioDe(c.Contexto)));
        Assert.Single(c.Envio.PedidosDe(c.Contexto.Clave));
    }

    [Fact]
    public async Task Escenario10_RecuperacionDelPedido_TrasRecargarOCerrarElNavegador()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Causa limeña", 2);
        await c.Envio.ConfirmarAsync();
        var clave = c.Envio.Pendiente!.ClaveIdempotencia;

        var recargado = await c.RecargarAsync();

        Assert.Equal(clave, recargado.Envio.Pendiente!.ClaveIdempotencia);
        Assert.Equal(2, recargado.Carrito.Unidades); // el carrito sigue ahí mientras se verifica
        var r = await recargado.Envio.ReintentarAsync(automatico: true); // lo que hace la revisión final al abrirse
        Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
        Assert.True(recargado.Carrito.Vacio);

        var otraVez = await recargado.RecargarAsync();
        Assert.Null(otraVez.Envio.Pendiente);
        Assert.Single(otraVez.Envio.PedidosDe(otraVez.Contexto.Clave));
    }

    [Fact]
    public async Task Escenario11_FalloDelAlmacenamientoDelNavegador_NoEnviaSinRespaldoNiPierdeElResultado()
    {
        var local = new LocalSimulado();

        // a) No se puede escribir: no se envía (podría duplicarse) y se informa; el carrito sigue en memoria.
        var a = await local.CelularAsync("demo-m05");
        a.Almacen.FallarEscrituras = true;
        a.Agregar("Lomo saltado");
        Assert.True(a.Carrito.PersistenciaFallida);
        var sinRespaldo = await a.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.SinRespaldo, sinRespaldo.Estado);
        Assert.Equal(MotivoBloqueo.AlmacenNoDisponible, sinRespaldo.Motivo);
        Assert.Contains("no lo enviamos", sinRespaldo.Mensaje);
        Assert.Empty(a.Pedidos.Envios);
        Assert.True(a.Envio.AlmacenNoDisponible);
        Assert.Equal(1, a.Carrito.Unidades);

        // b) No se puede leer si había un envío pendiente: tampoco se envía.
        var b = await local.CelularAsync("demo-m02");
        b.Almacen.FallarLecturaSi = clave => clave.StartsWith("sisweb.envio", StringComparison.Ordinal);
        var bRecargado = await b.RecargarAsync();
        bRecargado.Agregar("Chicha morada");
        Assert.Equal(EstadoConfirmacion.SinRespaldo, (await bRecargado.Envio.ConfirmarAsync()).Estado);
        Assert.Empty(bRecargado.Pedidos.Envios);

        // c) Se registró, pero no se pudo guardar en «Mis pedidos»: la referencia NO se borra hasta guardar el resultado.
        var c = await local.CelularAsync("demo-m03");
        c.Almacen.FallarEscrituraSi = clave => clave == EnvioPedidoState.ClavePedidos;
        var registrado = await c.PedirAsync("Arroz chaufa");
        Assert.True(c.Envio.AlmacenNoDisponible);
        Assert.NotNull(await c.Almacen.Interno.LeerAsync(EnvioPedidoState.ClaveEnvioDe(c.Contexto)));

        c.Almacen.FallarEscrituraSi = null;
        var cRecargado = await c.RecargarAsync();
        var recuperado = await cRecargado.Envio.ReintentarAsync(automatico: true);
        Assert.Equal(EstadoConfirmacion.Enviado, recuperado.Estado);
        Assert.Equal(registrado.Id, recuperado.Pedido!.Id);
        Assert.Single(cRecargado.Envio.PedidosDe(cRecargado.Contexto.Clave));
        Assert.Null(await c.Almacen.Interno.LeerAsync(EnvioPedidoState.ClaveEnvioDe(cRecargado.Contexto)));
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task Escenario12_ReintentosYClicsRepetidos_NoDuplicanPedidos()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        c.Agregar("Lomo saltado");
        var red = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        c.Pedidos.Pausa = red;

        // Doble clic en «Confirmar y enviar» mientras el primer envío sigue en la red.
        var primero = c.Envio.ConfirmarAsync();
        var segundo = c.Envio.ConfirmarAsync();
        red.SetResult();
        var resultados = await Task.WhenAll(primero, segundo);

        Assert.Contains(resultados, r => r.Estado == EstadoConfirmacion.Enviado);
        Assert.Contains(resultados, r => r.Estado == EstadoConfirmacion.EnCurso);
        Assert.Single(c.Pedidos.Envios);
        Assert.Equal(1, await local.PedidosEnServidorAsync());

        // Varios reintentos de un envío incierto: siempre la misma clave y un solo pedido.
        c.Pedidos.Pausa = null;
        c.Agregar("Chicha morada");
        c.Pedidos.FallosAntesDeLlegar = 2;
        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ReintentarAsync()).Estado);
        Assert.Equal(2, c.Envio.Pendiente!.Intentos);
        Assert.Equal(EstadoConfirmacion.Enviado, (await c.Envio.ReintentarAsync()).Estado);
        Assert.Equal(EstadoConfirmacion.Bloqueado, (await c.Envio.ReintentarAsync()).Estado); // ya no hay nada pendiente
        Assert.Single(c.Pedidos.Envios.Skip(1).Select(e => e.Clave).Distinct());
        Assert.Equal(2, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task Escenario13_IntentoDeConsultarPedidosDeOtroComensal_NoDevuelveDatos()
    {
        var local = new LocalSimulado();
        var ana = await local.CelularAsync("demo-m05");
        var beto = await local.CelularAsync("demo-m05");
        var pedidoAna = await ana.PedirAsync("Lomo saltado");
        var claveAna = ana.Pedidos.Envios[0].Clave;
        var solicitudAna = ana.Pedidos.Envios[0].Solicitud;

        Assert.Equal(EstadoConsulta.NoEncontrado, (await beto.Envio.ConsultarAsync(pedidoAna.Id)).Estado);
        Assert.Empty((await beto.Envio.ListarAsync()).Pedidos);
        Assert.Null(await local.Servidor.ConsultarAsync(beto.Contexto, ana.Contexto.SesionComensalId!.Value, pedidoAna.Id));

        // Reusar la Idempotency-Key de Ana desde la sesión de Beto no devuelve el pedido.
        var conSuSolicitud = await local.Servidor.EnviarAsync(beto.Contexto,
            solicitudAna with { SesionComensalId = beto.Contexto.SesionComensalId!.Value }, claveAna);
        var conLaDeAna = await local.Servidor.EnviarAsync(beto.Contexto, solicitudAna, claveAna);
        Assert.Equal(EstadoEnvio.NoAutorizado, conSuSolicitud.Estado);
        Assert.Equal(EstadoEnvio.NoAutorizado, conLaDeAna.Estado);
        Assert.Null(conSuSolicitud.Pedido);
        Assert.Null(conLaDeAna.Pedido);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task Escenario14_PedidoRechazadoPorElRestaurante()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenCajaRechaza);
        var pedido = await c.PedirAsync("Lomo saltado");

        local.Reloj.Avanzar(LocalSimulado.Paso);
        var rechazado = (await c.Envio.ConsultarAsync(pedido.Id)).Pedido!;

        Assert.Equal(EstadoPedido.Rechazado, rechazado.Estado);
        Assert.True(rechazado.EsFinal);
        Assert.False(rechazado.PendienteDePago);
        Assert.Equal("Sin cobro (pedido rechazado)", TextosPedido.Pago(rechazado));
        Assert.DoesNotContain("cocina", rechazado.MotivoRechazo!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(EstadoCobro.PedidoNoCobrable, (await local.CobrarAsync(c.Contexto, ModalidadPago.Agrupado, [pedido.Id])).Estado);
        Assert.Equal(EstadoCobro.SinPedidosPendientes, (await local.CobrarAsync(c.Contexto, ModalidadPago.MesaCompleta)).Estado);
        var copia = await c.Envio.CopiarAlCarritoAsync(rechazado);
        Assert.Equal(1, copia!.Agregadas);
        Assert.Equal(1, await local.PedidosEnServidorAsync()); // copiar no envía
    }
}

/// <summary>Revisión técnica del PR #32 · 3. Productos y disponibilidad (escenarios 15 a 20).</summary>
public class RevisionPr32DisponibilidadTests
{
    [Fact]
    public async Task Escenario15_ProductoAgotadoDespuesDeAgregarlo_SeDetectaSinRecargar()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        c.Agregar("Lomo saltado");
        c.Agregar("Chicha morada");
        IReadOnlyList<ItemCarrito>? afectados = null;
        c.Monitor.CarritoAfectado += items => afectados = items;

        // Cocina lo bloquea hasta fin del día; el aviso llega al instante (sin recargar).
        await local.Bloqueos.BloquearAsync(c.Contexto.SucursalId, c.Producto("Lomo saltado").Id, ModalidadBloqueo.HastaFinDelDia,
            motivoInterno: "Falta insumo: carne");

        Assert.Equal("Lomo saltado", Assert.Single(afectados!).Producto.Nombre);
        Assert.False(c.Carrito.Items.First(i => i.Producto.Nombre == "Lomo saltado").Producto.Disponible);
        Assert.False(c.Producto("Lomo saltado").Disponible);
        Assert.Equal(ResultadoAgregar.NoDisponible, c.Carrito.Agregar(c.Producto("Lomo saltado")));
        var r = await c.Envio.ConfirmarAsync();
        Assert.Equal(MotivoBloqueo.ProductosNoDisponibles, r.Motivo);
        Assert.Empty(c.Pedidos.Envios);

        var mensaje = TextosDisponibilidad.Detalle("Lomo saltado");
        Assert.Equal("Lo sentimos, Lomo saltado se ha agotado por hoy. Puedes retirarlo de tu pedido o elegir otro plato de nuestra carta.", mensaje);
        Assert.DoesNotContain("insumo", mensaje + ReglasConfirmacion.Mensaje(r.Motivo), StringComparison.OrdinalIgnoreCase);
        var alternativas = Alternativas.Sugerir(c.Revalidacion.Carta, c.Producto("Lomo saltado"));
        Assert.NotEmpty(alternativas);
        Assert.All(alternativas, p => Assert.True(p.Disponible && p.Publicado && p.CategoriaId == c.Producto("Lomo saltado").CategoriaId));
    }

    [Fact]
    public async Task Escenario16_ProductoOcultadoDuranteLaNavegacion_DesapareceDeLaCarta()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var causa = c.Producto("Causa limeña");
        c.Agregar("Causa limeña");
        Assert.Contains(CartaFiltro.Aplicar(c.Revalidacion.Carta!, "", null), p => p.Id == causa.Id);

        await local.Bloqueos.BloquearAsync(c.Contexto.SucursalId, causa.Id, ModalidadBloqueo.OcultoEnCarta);

        Assert.DoesNotContain(CartaFiltro.Aplicar(c.Revalidacion.Carta!, "", null), p => p.Id == causa.Id);
        Assert.Null(await ((ICatalogoService)local.Catalogo).ObtenerProductoAsync(c.Contexto.SucursalId, causa.Id));
        Assert.True(c.Carrito.TieneNoDisponibles);
        Assert.Equal(MotivoBloqueo.ProductosNoDisponibles, c.Envio.Evaluar());
    }

    [Fact]
    public async Task Escenario17_CambioDePrecioAntesDeConfirmar_SePideAceptarlo()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var lomo = c.Producto("Lomo saltado");
        c.Agregar("Lomo saltado", 2);

        await local.Ajustes.RegistrarAsync(c.Contexto.SucursalId, [(lomo.Id, lomo.Precio + 3m, (bool?)null)]);
        var r = await c.Envio.ConfirmarAsync();

        Assert.Equal(MotivoBloqueo.CambiosDePrecioSinConfirmar, r.Motivo);
        Assert.Empty(c.Pedidos.Envios);
        Assert.Equal(lomo.Precio, c.Carrito.Items[0].PrecioAnterior);
        Assert.True(c.Carrito.AceptarCambiosDePrecio());
        var enviado = await c.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Enviado, enviado.Estado);
        Assert.Equal((lomo.Precio + 3m) * 2, enviado.Pedido!.Total);
    }

    [Fact]
    public async Task Escenario18_RecuperacionDeDisponibilidad_SegunLaModalidadDeBloqueo()
    {
        var local = new LocalSimulado(); // 15:00 en Lima
        var c = await local.CelularAsync("demo-m05");
        var sede = c.Contexto.SucursalId;
        var lomo = c.Producto("Lomo saltado").Id;
        var chaufa = c.Producto("Arroz chaufa").Id;
        var ceviche = c.Producto("Ceviche clásico").Id;
        c.Agregar("Lomo saltado");

        await local.Bloqueos.BloquearAsync(sede, lomo, ModalidadBloqueo.Temporal, TimeSpan.FromMinutes(30));
        await local.Bloqueos.BloquearAsync(sede, chaufa, ModalidadBloqueo.HastaFinDelDia);
        await local.Bloqueos.BloquearAsync(sede, ceviche, ModalidadBloqueo.HastaHabilitacionManual);
        Assert.False(c.Producto("Lomo saltado").Disponible);
        var versionBloqueada = c.Revalidacion.Carta!.Version;

        // Temporal: vuelve solo al vencer (la versión de la carta cambia y el carrito se actualiza).
        local.Reloj.Avanzar(TimeSpan.FromMinutes(31));
        Assert.True(await c.Monitor.RevisarAhoraAsync());
        Assert.True(c.Producto("Lomo saltado").Disponible);
        Assert.True(c.Carrito.Items[0].Producto.Disponible);
        Assert.True(c.Revalidacion.Carta!.Version > versionBloqueada);
        Assert.False(c.Producto("Arroz chaufa").Disponible);

        // Fin del día operativo: hasta las 04:00 de Lima del día siguiente.
        local.Reloj.Avanzar(TimeSpan.FromHours(12) + TimeSpan.FromMinutes(28)); // 03:59
        await c.Monitor.RevisarAhoraAsync();
        Assert.False(c.Producto("Arroz chaufa").Disponible);
        local.Reloj.Avanzar(TimeSpan.FromMinutes(1)); // 04:00
        await c.Monitor.RevisarAhoraAsync();
        Assert.True(c.Producto("Arroz chaufa").Disponible);

        // Habilitación manual: sigue bloqueado hasta que el personal lo habilita.
        Assert.False(c.Producto("Ceviche clásico").Disponible);
        await local.Bloqueos.HabilitarAsync(sede, ceviche);
        Assert.True(c.Producto("Ceviche clásico").Disponible);
        Assert.Empty(await local.Bloqueos.VigentesAsync(sede));
    }

    [Fact]
    public async Task Escenario19_DisponibilidadDiferenteDelMismoProductoEntreSucursales()
    {
        var local = new LocalSimulado();
        var centro = await local.CelularAsync("demo-m05");
        var norte = await local.CelularAsync("norte-m05");
        var causa = centro.Producto("Causa limeña").Id;
        Assert.Equal(causa, norte.Producto("Causa limeña").Id); // mismo producto en las dos sedes

        await local.Bloqueos.BloquearAsync(centro.Contexto.SucursalId, causa, ModalidadBloqueo.HastaFinDelDia);

        Assert.False(centro.Producto("Causa limeña").Disponible);
        Assert.True(norte.Producto("Causa limeña").Disponible);
        Assert.Equal(ResultadoAgregar.NoDisponible, centro.Carrito.Agregar(centro.Producto("Causa limeña")));
        var pedidoNorte = await norte.PedirAsync("Causa limeña");
        Assert.Equal("Causa limeña", Assert.Single(pedidoNorte.Lineas).Nombre);

        // El servidor también lo rechaza en la sede donde está bloqueado.
        var directo = await local.Servidor.EnviarAsync(centro.Contexto,
            new SolicitudPedido(centro.Contexto.SesionMesaId!.Value, centro.Contexto.SesionComensalId!.Value, centro.Revalidacion.Carta!.Version,
                MediosPago.Caja, null, [new LineaSolicitudPedido(causa, 1, null)]), "centro-causa");
        Assert.Equal(EstadoEnvio.CartaCambiada, directo.Estado);
    }

    [Fact]
    public async Task Escenario20_ConservacionDeLosProductosValidosDelCarrito()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        c.Agregar("Lomo saltado", 2);
        c.Agregar("Chicha morada", 1);
        c.Agregar("Causa limeña", 1);
        var validos = c.Producto("Chicha morada").Precio + c.Producto("Causa limeña").Precio;

        await local.Bloqueos.BloquearAsync(c.Contexto.SucursalId, c.Producto("Lomo saltado").Id, ModalidadBloqueo.HastaFinDelDia);
        var retiradas = c.Carrito.QuitarNoDisponibles();

        Assert.Equal("Lomo saltado", Assert.Single(retiradas).Producto.Nombre);
        Assert.Equal(2, c.Carrito.Items.Count);
        Assert.Equal(validos, c.Carrito.Subtotal); // importe actualizado al instante
        var pedido = (await c.Envio.ConfirmarAsync()).Pedido!;
        Assert.Equal(2, pedido.Lineas.Count);
        Assert.Equal(validos, pedido.Total);
    }

    [Fact]
    public async Task ElBloqueo_NoModificaPedidosYaAceptados()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var pedido = await c.PedirAsync("Lomo saltado");
        local.Reloj.Avanzar(LocalSimulado.Paso); // aceptado por caja

        await local.Bloqueos.BloquearAsync(c.Contexto.SucursalId, pedido.Lineas[0].ProductoId, ModalidadBloqueo.HastaHabilitacionManual);
        local.Reloj.Avanzar(LocalSimulado.Paso);
        var despues = (await c.Envio.ConsultarAsync(pedido.Id)).Pedido!;

        Assert.Equal(EstadoPedido.EnPreparacion, despues.Estado);
        Assert.Equal(pedido.Total, despues.Total);
        Assert.Equal(pedido.Lineas, despues.Lineas);
    }

    [Fact]
    public async Task ElMotivoInterno_NuncaLlegaALaCartaDelCliente()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        await local.Bloqueos.BloquearAsync(c.Contexto.SucursalId, c.Producto("Lomo saltado").Id, ModalidadBloqueo.Temporal,
            motivoInterno: "Bloqueado por cocina: falta insumo");

        var json = JsonSerializer.Serialize(await local.Catalogo.ObtenerCartaAsync(c.Contexto.SucursalId));

        Assert.DoesNotContain("insumo", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cocina", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Bloqueado por cocina: falta insumo", Assert.Single(await local.Bloqueos.VigentesAsync(c.Contexto.SucursalId)).MotivoInterno);
    }

    [Fact]
    public async Task ElMonitor_LiberaRecursos_YDejaDeEscucharAlDesecharse()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        Assert.True(c.Monitor.Activo);

        await c.Monitor.DisposeAsync();
        await local.Bloqueos.BloquearAsync(c.Contexto.SucursalId, c.Producto("Lomo saltado").Id, ModalidadBloqueo.HastaFinDelDia);

        Assert.False(c.Monitor.Activo);
        Assert.True(c.Producto("Lomo saltado").Disponible); // ya no se actualizó solo
        Assert.False(await c.Monitor.RevisarAhoraAsync());
    }

    [Theory]
    [InlineData("2026-12-17T20:00:00Z", "2026-12-18T09:00:00Z")] // 15:00 Lima → 04:00 del día siguiente
    [InlineData("2026-12-18T07:30:00Z", "2026-12-18T09:00:00Z")] // 02:30 Lima → 04:00 del mismo día
    [InlineData("2026-12-18T09:00:00Z", "2026-12-19T09:00:00Z")] // justo al cierre → el siguiente
    public void FinDelDiaOperativo_EsALas4DeLaMananaEnLima(string ahora, string esperado)
        => Assert.Equal(DateTimeOffset.Parse(esperado), BloqueosProductoDemo.FinDelDiaOperativo(DateTimeOffset.Parse(ahora)));
}

/// <summary>Revisión técnica del PR #32 · 4. Pagos (escenarios 21 a 25).</summary>
public class RevisionPr32PagosTests
{
    [Fact]
    public async Task Escenario21_PedidoEntregadoConPagoPendiente()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var pedido = await c.PedirAsync("Lomo saltado");

        local.Reloj.Avanzar(LocalSimulado.Paso * 4);
        var entregado = (await c.Envio.ConsultarAsync(pedido.Id)).Pedido!;
        local.Reloj.Avanzar(TimeSpan.FromHours(1));
        var unaHoraDespues = (await c.Envio.ConsultarAsync(pedido.Id)).Pedido!;

        Assert.Equal(EstadoPedido.Entregado, entregado.Estado);
        Assert.Equal(EstadoPago.PendienteEnCaja, entregado.EstadoPago);
        Assert.False(entregado.EsFinal); // el seguimiento continúa hasta que se cobre
        Assert.Equal("Entregado · pago pendiente en caja", TextosPedido.Pago(entregado));
        Assert.Equal(EstadoPago.PendienteEnCaja, unaHoraDespues.EstadoPago); // el pago ya no se simula por tiempo
    }

    [Fact]
    public async Task Escenario22_PedidoPagadoIndividualmente()
    {
        var local = new LocalSimulado();
        var ana = await local.CelularAsync("demo-m05");
        var beto = await local.CelularAsync("demo-m05");
        var deAna = await ana.PedirAsync("Lomo saltado");
        var deBeto = await beto.PedirAsync("Ceviche clásico");

        var cobro = await local.CobrarAsync(ana.Contexto, ModalidadPago.Individual, comensal: ana.Contexto.SesionComensalId);

        Assert.Equal(EstadoCobro.Registrado, cobro.Estado);
        Assert.Equal(deAna.Total, cobro.Total);
        var pagado = await local.PedidoAsync(ana, deAna.Id);
        Assert.Equal(EstadoPago.Pagado, pagado.EstadoPago);
        Assert.Equal(ModalidadPago.Individual, pagado.ModalidadCobro);
        Assert.Equal("Pagado individualmente en caja (DEMO)", TextosPedido.Pago(pagado));
        Assert.Equal(EstadoPago.PendienteEnCaja, (await local.PedidoAsync(beto, deBeto.Id)).EstadoPago);

        // En el pago individual no se pueden incluir pedidos de otra persona.
        Assert.Equal(EstadoCobro.Invalido,
            (await local.CobrarAsync(ana.Contexto, ModalidadPago.Individual, [deBeto.Id], ana.Contexto.SesionComensalId)).Estado);
    }

    [Fact]
    public async Task Escenario23_PedidoPagadoMedianteUnaCuentaAgrupada()
    {
        var local = new LocalSimulado();
        var ana = await local.CelularAsync("demo-m05");
        var beto = await local.CelularAsync("demo-m05");
        var carla = await local.CelularAsync("demo-m05");
        var a = await ana.PedirAsync("Lomo saltado");
        var b = await beto.PedirAsync("Ceviche clásico");
        var c = await carla.PedirAsync("Chicha morada");

        var agrupado = await local.CobrarAsync(ana.Contexto, ModalidadPago.Agrupado, [a.Id, b.Id]);

        Assert.Equal(EstadoCobro.Registrado, agrupado.Estado);
        Assert.Equal(a.Total + b.Total, agrupado.Total);
        var pagadoA = await local.PedidoAsync(ana, a.Id);
        var pagadoB = await local.PedidoAsync(beto, b.Id);
        Assert.Equal(ModalidadPago.Agrupado, pagadoA.ModalidadCobro);
        Assert.Equal(pagadoA.CobroNumero, pagadoB.CobroNumero);
        Assert.Equal("Pagado en una cuenta agrupada (DEMO)", TextosPedido.Pago(pagadoB));
        Assert.Equal(EstadoPago.PendienteEnCaja, (await local.PedidoAsync(carla, c.Id)).EstadoPago);

        // La mesa completa cobra solo lo que quedaba pendiente.
        var mesa = await local.CobrarAsync(carla.Contexto, ModalidadPago.MesaCompleta);
        Assert.Equal(c.Id, Assert.Single(mesa.PedidoIds!));
        Assert.Equal(ModalidadPago.MesaCompleta, (await local.PedidoAsync(carla, c.Id)).ModalidadCobro);
    }

    [Fact]
    public async Task Escenario24_NuevosPedidosDespuesDeHaberPagadoConsumosAnteriores()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var primero = await c.PedirAsync("Lomo saltado");
        Assert.Equal(EstadoCobro.Registrado,
            (await local.CobrarAsync(c.Contexto, ModalidadPago.Individual, comensal: c.Contexto.SesionComensalId)).Estado);

        var segundo = await c.PedirAsync("Suspiro limeño"); // nueva ronda en la misma atención

        Assert.Equal(c.Contexto.SesionMesaId, (await local.Servidor.PedidosDeAtencionAsync(c.Contexto.SucursalId, c.Contexto.MesaId,
            c.Contexto.SesionMesaId!.Value)).Select(_ => c.Contexto.SesionMesaId).Distinct().Single());
        Assert.Equal(EstadoPago.PendienteEnCaja, segundo.EstadoPago);
        var mesa = await local.CobrarAsync(c.Contexto, ModalidadPago.MesaCompleta);
        Assert.Equal(segundo.Id, Assert.Single(mesa.PedidoIds!));
        Assert.Equal(segundo.Total, mesa.Total);
        Assert.Equal(ModalidadPago.Individual, (await local.PedidoAsync(c, primero.Id)).ModalidadCobro);
        var lista = (await c.Envio.ListarAsync()).Pedidos;
        Assert.All(lista, p => Assert.Equal(EstadoPago.Pagado, p.EstadoPago));
    }

    [Fact]
    public async Task Escenario25_SegundaSolicitudDePago_SobreUnPedidoYaCobrado_SeRechaza()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var pedido = await c.PedirAsync("Lomo saltado");

        var primero = await local.CobrarAsync(c.Contexto, ModalidadPago.Individual, [pedido.Id], c.Contexto.SesionComensalId, "cobro-caja-1");
        var dobleClic = await local.CobrarAsync(c.Contexto, ModalidadPago.Individual, [pedido.Id], c.Contexto.SesionComensalId, "cobro-caja-1");
        var otraVez = await local.CobrarAsync(c.Contexto, ModalidadPago.Individual, [pedido.Id], c.Contexto.SesionComensalId);
        var agrupado = await local.CobrarAsync(c.Contexto, ModalidadPago.Agrupado, [pedido.Id]);
        var mesa = await local.CobrarAsync(c.Contexto, ModalidadPago.MesaCompleta);
        var online = await local.CobrarAsync(c.Contexto, ModalidadPago.Online, [pedido.Id]);

        Assert.Equal(EstadoCobro.Registrado, primero.Estado);
        Assert.True(dobleClic.Repetido); // misma clave: mismo cobro, no otro
        Assert.Equal(primero.CobroNumero, dobleClic.CobroNumero);
        Assert.Equal(EstadoCobro.YaCobrado, otraVez.Estado);
        Assert.Equal(EstadoCobro.YaCobrado, agrupado.Estado);
        Assert.Equal(EstadoCobro.SinPedidosPendientes, mesa.Estado);
        Assert.Equal(EstadoCobro.ModalidadNoHabilitada, online.Estado);
        Assert.Equal(primero.CobroNumero, (await local.PedidoAsync(c, pedido.Id)).CobroNumero);
    }
}

/// <summary>Revisión técnica del PR #32: reglas de apoyo (aislamiento del carrito y textos).</summary>
public class RevisionPr32ApoyoTests
{
    [Fact]
    public async Task OtroComensalEnLaMismaAtencion_EmpiezaConCarritoVacio()
    {
        var carrito = new CarritoState(new SesionAlmacenMemoria());
        await carrito.InicializarAsync();
        var contexto = (await new MesaServiceSimulado().ValidarAsync("demo-m05")).Contexto!;
        carrito.AsignarMesa(contexto.Clave, contexto.SesionComensalId);
        carrito.Agregar(Soporte.Producto(), 2);

        Assert.False(carrito.AsignarMesa(contexto.Clave, contexto.SesionComensalId)); // mismo comensal: se conserva
        Assert.Equal(2, carrito.Unidades);
        Assert.True(carrito.AsignarMesa(contexto.Clave, Guid.NewGuid())); // otro comensal: no hereda
        Assert.True(carrito.Vacio);
    }

    [Fact]
    public async Task VolverAEscanear_ConservaElComensal_SoloSiLaAtencionSigueAbierta()
    {
        var mesas = new MesaServiceSimulado();
        var primero = (await mesas.ValidarAsync("demo-m05")).Contexto!;
        var mismo = (await mesas.ValidarAsync("demo-m05", primero.Identidad)).Contexto!;
        Assert.Equal(primero.SesionComensalId, mismo.SesionComensalId);
        Assert.Equal(EstadoSesionMesa.Vigente, await mesas.VerificarSesionAsync(mismo, mismo.SesionComensalId!.Value));
        Assert.Equal(EstadoSesionMesa.ComensalNoRegistrado, await mesas.VerificarSesionAsync(mismo, Guid.NewGuid()));

        await mesas.CerrarAtencionAsync(primero.SucursalId, primero.MesaId);
        var nuevo = (await mesas.ValidarAsync("demo-m05", primero.Identidad)).Contexto!;

        Assert.NotEqual(primero.SesionComensalId, nuevo.SesionComensalId);
        Assert.Equal(EstadoSesionMesa.AtencionCerrada, await mesas.VerificarSesionAsync(primero, primero.SesionComensalId!.Value));
    }

    [Fact]
    public void ClavesDeMesaAtencionYComensal_SonDistintasYEstables()
    {
        var sesion = Guid.NewGuid();
        var comensal = Guid.NewGuid();
        var c = new ContextoMesa("t", Guid.NewGuid(), "Sede", Guid.NewGuid(), "Salón", 5, DateTimeOffset.MaxValue, sesion, Guid.NewGuid(), comensal);

        Assert.StartsWith(c.ClaveMesa, c.Clave);
        Assert.StartsWith(c.Clave, c.ClaveComensal);
        Assert.Contains(sesion.ToString("N"), c.Clave);
        Assert.EndsWith(comensal.ToString("N"), c.ClaveComensal);
        Assert.True(c.TieneSesion);
        Assert.False((c with { SesionComensalId = null }).TieneSesion);
    }

    [Theory]
    [InlineData(ModalidadPago.Individual, true)]
    [InlineData(ModalidadPago.Agrupado, true)]
    [InlineData(ModalidadPago.MesaCompleta, true)]
    [InlineData(ModalidadPago.Online, false)]
    public void Modalidades_EnLineaSigueDeshabilitada(ModalidadPago modalidad, bool habilitada)
    {
        Assert.Equal(habilitada, ModalidadesPago.Habilitada(modalidad));
        Assert.False(string.IsNullOrWhiteSpace(ModalidadesPago.Descripcion(modalidad)));
    }
}

/// <summary>
/// Segunda revisión técnica del PR #32:
/// 1) Validación estricta de vigencia de sesión en recuperación por Idempotency-Key, consultas y listado.
/// 2) Diferenciación entre recarga de página (sessionStorage) y cierre/reapertura del navegador (pérdida de sessionStorage).
/// 3) Configuración del cierre del día operativo por sucursal (sin horario fijo 04:00, cruce de medianoche, bloqueos manuales).
/// </summary>
public class RevisionPr32SegundaRevisionTests
{
    // --- 1. Validación de sesiones y autorización de pedidos ---

    [Fact]
    public async Task IdempotencyKey_ConSesionVencida_NoDevuelvePedidoNiCreaDuplicado()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Lomo saltado");

        // El pedido se registró pero se perdió la respuesta.
        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
        var pendiente = c.Envio.Pendiente!;

        // La sesión vence antes de que el cliente reintente.
        local.Reloj.Avanzar(TimeSpan.FromHours(3));
        var r = await local.Servidor.EnviarAsync(pendiente.Contexto, pendiente.Solicitud, pendiente.ClaveIdempotencia);

        Assert.Equal(EstadoEnvio.SesionInvalida, r.Estado);
        Assert.Equal(EstadoSesionMesa.Vencida, r.Sesion);
        Assert.Null(r.Pedido);
        Assert.Contains("venció", r.Mensaje!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task IdempotencyKey_ConAtencionCerrada_NoDevuelvePedidoNiCreaDuplicado()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Causa limeña");

        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        var pendiente = c.Envio.Pendiente!;

        // Caja cierra la atención antes de que llegue el reintento.
        await local.Mesas.CerrarAtencionAsync(c.Contexto.SucursalId, c.Contexto.MesaId);
        var r = await local.Servidor.EnviarAsync(pendiente.Contexto, pendiente.Solicitud, pendiente.ClaveIdempotencia);

        Assert.Equal(EstadoEnvio.SesionInvalida, r.Estado);
        Assert.Equal(EstadoSesionMesa.AtencionCerrada, r.Sesion);
        Assert.Null(r.Pedido);
        Assert.Contains("cerró", r.Mensaje!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task IdempotencyKey_ConQrRevocado_NoDevuelvePedidoNiCreaDuplicado()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Chicha morada");

        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        var pendiente = c.Envio.Pendiente!;

        await local.Mesas.RevocarQrAsync(MesaServiceSimulado.TokenEnvioIncierto);
        var r = await local.Servidor.EnviarAsync(pendiente.Contexto, pendiente.Solicitud, pendiente.ClaveIdempotencia);

        Assert.Equal(EstadoEnvio.SesionInvalida, r.Estado);
        Assert.Equal(EstadoSesionMesa.QrRevocado, r.Sesion);
        Assert.Null(r.Pedido);
        Assert.Contains("QR", r.Mensaje!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task ConsultaYListado_ConSesionVencida_RechazanConMensajeParaReescanear()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var pedido = await c.PedirAsync("Lomo saltado");

        local.Reloj.Avanzar(TimeSpan.FromHours(3));

        var consulta = await c.Envio.ConsultarAsync(pedido.Id);
        var lista = await c.Envio.ListarAsync();

        Assert.Equal(EstadoConsulta.SesionInvalida, consulta.Estado);
        Assert.Equal(EstadoSesionMesa.Vencida, consulta.Sesion);
        Assert.Null(consulta.Pedido);
        Assert.Contains("QR", consulta.Mensaje!, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(EstadoConsulta.SesionInvalida, lista.Estado);
        Assert.Equal(EstadoSesionMesa.Vencida, lista.Sesion);
        Assert.Empty(lista.Pedidos);
        Assert.Contains("QR", lista.Mensaje!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConsultaYListado_ConAtencionCerrada_RechazanConMensajeParaReescanear()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var pedido = await c.PedirAsync("Causa limeña");

        await local.Mesas.CerrarAtencionAsync(c.Contexto.SucursalId, c.Contexto.MesaId);

        var consulta = await c.Envio.ConsultarAsync(pedido.Id);
        var lista = await c.Envio.ListarAsync();

        Assert.Equal(EstadoConsulta.SesionInvalida, consulta.Estado);
        Assert.Equal(EstadoSesionMesa.AtencionCerrada, consulta.Sesion);
        Assert.Null(consulta.Pedido);
        Assert.Contains("cerró", consulta.Mensaje!, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(EstadoConsulta.SesionInvalida, lista.Estado);
        Assert.Equal(EstadoSesionMesa.AtencionCerrada, lista.Sesion);
        Assert.Empty(lista.Pedidos);
    }

    [Fact]
    public async Task ConsultaYListado_ConQrRevocado_RechazanConMensajeParaReescanear()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var pedido = await c.PedirAsync("Anticuchos");

        await local.Mesas.RevocarQrAsync("demo-m05");

        var consulta = await c.Envio.ConsultarAsync(pedido.Id);
        var lista = await c.Envio.ListarAsync();

        Assert.Equal(EstadoConsulta.SesionInvalida, consulta.Estado);
        Assert.Equal(EstadoSesionMesa.QrRevocado, consulta.Sesion);
        Assert.Null(consulta.Pedido);
        Assert.Contains("QR", consulta.Mensaje!, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(EstadoConsulta.SesionInvalida, lista.Estado);
        Assert.Equal(EstadoSesionMesa.QrRevocado, lista.Sesion);
        Assert.Empty(lista.Pedidos);
    }

    [Fact]
    public async Task NuevaAtencion_NoAccedeAPedidosDeAtencionAnterior_NiPorConsultaNiPorIdempotencia()
    {
        var local = new LocalSimulado();
        var anterior = await local.CelularAsync("demo-m05");
        var pedidoViejo = await anterior.PedirAsync("Lomo saltado");
        var claveVieja = anterior.Pedidos.Envios[0].Clave;
        var solicitudVieja = anterior.Pedidos.Envios[0].Solicitud;

        // Caja cierra la atención anterior y entra un nuevo cliente a la misma mesa.
        await local.Mesas.CerrarAtencionAsync(anterior.Contexto.SucursalId, anterior.Contexto.MesaId);
        var nuevo = await local.CelularAsync("demo-m05");

        Assert.Equal(EstadoConsulta.NoEncontrado, (await nuevo.Envio.ConsultarAsync(pedidoViejo.Id)).Estado);
        Assert.Empty((await nuevo.Envio.ListarAsync()).Pedidos);

        // Incluso intentando reutilizar la clave de idempotencia de la atención anterior, se bloquea sin datos.
        var intento = await local.Servidor.EnviarAsync(
            nuevo.Contexto,
            solicitudVieja with { SesionMesaId = nuevo.Contexto.SesionMesaId!.Value, SesionComensalId = nuevo.Contexto.SesionComensalId!.Value },
            claveVieja);
        Assert.Equal(EstadoEnvio.NoAutorizado, intento.Estado);
        Assert.Null(intento.Pedido);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task PedidoLegitimoConRespuestaPerdida_RecuperableMientrasSesionEstaAbierta_YProtegidoSiSeCierra()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Lomo saltado");

        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        var pendiente = c.Envio.Pendiente!;

        // 1) Mientras la atención sigue abierta, reintentar con la misma clave recupera el pedido sin duplicar.
        var recuperado = await local.Servidor.EnviarAsync(pendiente.Contexto, pendiente.Solicitud, pendiente.ClaveIdempotencia);
        Assert.Equal(EstadoEnvio.Registrado, recuperado.Estado);
        Assert.True(recuperado.Repetido);
        Assert.Equal(1, await local.PedidosEnServidorAsync());

        // 2) Una vez cerrada la atención, esa misma referencia ya NO expone el pedido ni crea duplicados.
        await local.Mesas.CerrarAtencionAsync(c.Contexto.SucursalId, c.Contexto.MesaId);
        var trasCierre = await local.Servidor.EnviarAsync(pendiente.Contexto, pendiente.Solicitud, pendiente.ClaveIdempotencia);
        Assert.Equal(EstadoEnvio.SesionInvalida, trasCierre.Estado);
        Assert.Null(trasCierre.Pedido);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    // --- 2. Recuperación al cerrar el navegador vs recargar la página ---

    [Fact]
    public async Task Escenario10a_RecargaDePagina_ConservaSessionStorageYRecuperaPendienteSinDuplicar()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Lomo saltado");

        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        var claveOriginal = c.Envio.Pendiente!.ClaveIdempotencia;

        // Recarga de página (F5): sessionStorage se conserva.
        var recargado = await c.RecargarAsync();
        Assert.NotNull(recargado.Envio.Pendiente);
        Assert.Equal(claveOriginal, recargado.Envio.Pendiente!.ClaveIdempotencia);
        Assert.Null(recargado.Envio.AvisoTrasCierre);

        var r = await recargado.Envio.ReintentarAsync(automatico: true);
        Assert.Equal(EstadoConfirmacion.Enviado, r.Estado);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task Escenario10b_CierreYReaperturaDeNavegador_RecuperaPedidosDesdeServidorSinGuardarDatosSensibles()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        var comensalOriginal = c.Contexto.SesionComensalId!.Value;
        Assert.Equal(ResultadoAgregar.Agregado, c.Carrito.Agregar(c.Producto("Lomo saltado"), 1, "Sin cebolla, alergia severa"));

        // Se registra en el servidor, se pierde la respuesta y el cliente CIERRA por completo el navegador.
        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        Assert.Equal(1, await local.PedidosEnServidorAsync());

        // Verificar que localStorage NO contiene datos sensibles del pedido (ni platos, ni observaciones, ni precios).
        var contenidoLocal = string.Join(" ", c.AlmacenLocal.Claves.Select(k => c.AlmacenLocal.LeerAsync(k).Result ?? ""));
        Assert.DoesNotContain("Lomo saltado", contenidoLocal, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alergia", contenidoLocal, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("32.00", contenidoLocal);
        Assert.DoesNotContain("Precio", contenidoLocal, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lineas", contenidoLocal, StringComparison.OrdinalIgnoreCase);

        // Cierre completo y reapertura: sessionStorage está vacío; el cliente vuelve a escanear el QR.
        var reabierto = await c.CerrarYReabrirNavegadorAsync(MesaServiceSimulado.TokenEnvioIncierto);

        // Se recupera el mismo comensal porque la atención sigue abierta y se recuperan los pedidos desde el servidor.
        Assert.Equal(comensalOriginal, reabierto.Contexto.SesionComensalId);
        Assert.Null(reabierto.Envio.Pendiente);
        Assert.NotNull(reabierto.Envio.AvisoTrasCierre);
        Assert.True(reabierto.Carrito.Vacio);

        var lista = await reabierto.Envio.ListarAsync();
        Assert.Equal(EstadoConsulta.Encontrado, lista.Estado);
        Assert.Single(lista.Pedidos);
        Assert.Equal(1, await local.PedidosEnServidorAsync());

        await reabierto.Envio.DescartarAvisoTrasCierreAsync();
        Assert.Null(reabierto.Envio.AvisoTrasCierre);
    }

    [Fact]
    public async Task Escenario10c_CierreDeNavegadorSinLocalStorage_NoGeneraDuplicados()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        c.Agregar("Lomo saltado");
        Assert.Equal(EstadoConfirmacion.Verificando, (await c.Envio.ConfirmarAsync()).Estado);
        Assert.Equal(1, await local.PedidosEnServidorAsync());

        // Pérdida total del almacenamiento local (p. ej. modo privado cerrado).
        var reabierto = await c.CerrarYReabrirNavegadorAsync(MesaServiceSimulado.TokenEnvioIncierto, conservarLocalStorage: false);

        Assert.NotEqual(c.Contexto.SesionComensalId, reabierto.Contexto.SesionComensalId);
        Assert.True(reabierto.Carrito.Vacio);
        Assert.Null(reabierto.Envio.Pendiente);
        Assert.Equal(1, await local.PedidosEnServidorAsync()); // Nunca reenvía a ciegas ni duplica.
    }

    [Fact]
    public async Task Escenario10d_CierreDeNavegador_TrasCerrarAtencion_NoHeredaIdentidadNiPedidos()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        await c.PedirAsync("Causa limeña");

        await local.Mesas.CerrarAtencionAsync(c.Contexto.SucursalId, c.Contexto.MesaId);
        var reabierto = await c.CerrarYReabrirNavegadorAsync("demo-m05");

        Assert.NotEqual(c.Contexto.SesionMesaId, reabierto.Contexto.SesionMesaId);
        Assert.NotEqual(c.Contexto.SesionComensalId, reabierto.Contexto.SesionComensalId);
        Assert.Empty((await reabierto.Envio.ListarAsync()).Pedidos);
    }

    // --- 3. Configuración del cierre del día operativo por sucursal ---

    [Fact]
    public async Task DiaOperativo_DistintosHorariosPorSucursal_RehabilitaCadaSedeEnSuHorario()
    {
        // 17/12/2026 23:00 hora de Lima (UTC-5) = 18/12/2026 04:00 UTC.
        var inicio = new DateTimeOffset(2026, 12, 17, 23, 0, 0, TimeSpan.FromHours(-5));
        var config = new ConfiguracionDiaOperativo(
            cierrePorDefecto: TimeSpan.FromHours(4),
            zonaHoraria: TimeSpan.FromHours(-5),
            cierrePorSucursal: new Dictionary<Guid, TimeSpan>
            {
                [SedesDemo.Centro.Id] = TimeSpan.FromHours(4), // 04:00
                [SedesDemo.Norte.Id] = TimeSpan.FromHours(2),  // 02:00
            });
        var local = new LocalSimulado(inicio, config);
        var centro = await local.CelularAsync("demo-m05");
        var norte = await local.CelularAsync("norte-m05");
        var causa = centro.Producto("Causa limeña");

        var bCentro = await local.Bloqueos.BloquearAsync(SedesDemo.Centro.Id, causa.Id, ModalidadBloqueo.HastaFinDelDia);
        var bNorte = await local.Bloqueos.BloquearAsync(SedesDemo.Norte.Id, causa.Id, ModalidadBloqueo.HastaFinDelDia);

        Assert.Equal(new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.FromHours(-5)), bCentro.HastaUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.FromHours(-5)), bNorte.HastaUtc);

        // Avanzamos 3 h 30 m -> 02:30 Lima: Norte ya rehabilitó; Centro sigue agotado.
        local.Reloj.Avanzar(TimeSpan.FromHours(3.5));
        var cartaNorte = await local.Catalogo.ObtenerCartaSinCacheAsync(SedesDemo.Norte.Id);
        var cartaCentro = await local.Catalogo.ObtenerCartaSinCacheAsync(SedesDemo.Centro.Id);
        Assert.True(cartaNorte.Productos.First(p => p.Id == causa.Id).Disponible);
        Assert.False(cartaCentro.Productos.First(p => p.Id == causa.Id).Disponible);

        // Avanzamos 2 h más -> 04:30 Lima: Centro también se rehabilita automáticamente.
        local.Reloj.Avanzar(TimeSpan.FromHours(2));
        cartaCentro = await local.Catalogo.ObtenerCartaSinCacheAsync(SedesDemo.Centro.Id);
        Assert.True(cartaCentro.Productos.First(p => p.Id == causa.Id).Disponible);
    }

    [Theory]
    // Local que cierra después de medianoche (02:00): antes y después de las 00:00.
    [InlineData("2026-12-17T23:15:00-05:00", "02:00", "2026-12-18T02:00:00-05:00")]
    [InlineData("2026-12-18T00:45:00-05:00", "02:00", "2026-12-18T02:00:00-05:00")]
    [InlineData("2026-12-18T02:00:00-05:00", "02:00", "2026-12-19T02:00:00-05:00")]
    // Local que cierra antes de medianoche (23:30): antes y después del cierre.
    [InlineData("2026-12-17T21:00:00-05:00", "23:30", "2026-12-17T23:30:00-05:00")]
    [InlineData("2026-12-17T23:45:00-05:00", "23:30", "2026-12-18T23:30:00-05:00")]
    public void DiaOperativo_CruceDeMedianoche_CalculaProximoCierreCorrectamente(string ahora, string horaCierre, string esperado)
    {
        var cierre = TimeSpan.Parse(horaCierre, System.Globalization.CultureInfo.InvariantCulture);
        var calculado = ConfiguracionDiaOperativo.CalcularProximoCierreUtc(
            DateTimeOffset.Parse(ahora), cierre, TimeSpan.FromHours(-5));
        Assert.Equal(DateTimeOffset.Parse(esperado), calculado);
    }

    [Fact]
    public async Task DiaOperativo_BloqueoManual_PermaneceBloqueadoDespuesDelCierreDelDia()
    {
        var inicio = new DateTimeOffset(2026, 12, 17, 23, 30, 0, TimeSpan.FromHours(-5));
        var config = new ConfiguracionDiaOperativo(cierrePorDefecto: TimeSpan.FromHours(1)); // 01:00
        var local = new LocalSimulado(inicio, config);
        var c = await local.CelularAsync("demo-m05");
        var causa = c.Producto("Causa limeña");
        var lomo = c.Producto("Lomo saltado");

        await local.Bloqueos.BloquearAsync(SedesDemo.Centro.Id, causa.Id, ModalidadBloqueo.HastaFinDelDia);
        await local.Bloqueos.BloquearAsync(SedesDemo.Centro.Id, lomo.Id, ModalidadBloqueo.HastaHabilitacionManual, motivoInterno: "sin stock");

        // Pasa el cierre del día operativo (01:00 -> 02:00).
        local.Reloj.Avanzar(TimeSpan.FromHours(2.5));
        var carta = await local.Catalogo.ObtenerCartaSinCacheAsync(SedesDemo.Centro.Id);
        Assert.True(carta.Productos.First(p => p.Id == causa.Id).Disponible);  // Se rehabilitó automáticamente.
        Assert.False(carta.Productos.First(p => p.Id == lomo.Id).Disponible);  // Manual sigue bloqueado.

        // Solo se habilita cuando personal autorizado lo retira.
        await local.Bloqueos.HabilitarAsync(SedesDemo.Centro.Id, lomo.Id);
        carta = await local.Catalogo.ObtenerCartaSinCacheAsync(SedesDemo.Centro.Id);
        Assert.True(carta.Productos.First(p => p.Id == lomo.Id).Disponible);
    }

    [Fact]
    public void DiaOperativo_ConfiguracionDesdeAppSettings_SeLeePorSucursal()
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DiaOperativo:ZonaHorariaHoras"] = "-5",
                ["DiaOperativo:CierrePorDefecto"] = "03:30",
                [$"DiaOperativo:CierrePorSucursal:{SedesDemo.Centro.Id:D}"] = "04:00",
                [$"DiaOperativo:CierrePorSucursal:{SedesDemo.Norte.Id:D}"] = "23:30",
            })
            .Build();

        var dia = AdaptadoresWeb.LeerDiaOperativo(cfg);
        Assert.Equal(TimeSpan.FromHours(-5), dia.ZonaHoraria);
        Assert.Equal(new TimeSpan(3, 30, 0), dia.CierrePorDefecto);
        Assert.Equal(new TimeSpan(4, 0, 0), dia.HoraDeCierre(SedesDemo.Centro.Id));
        Assert.Equal(new TimeSpan(23, 30, 0), dia.HoraDeCierre(SedesDemo.Norte.Id));
        Assert.Equal(new TimeSpan(3, 30, 0), dia.HoraDeCierre(Guid.NewGuid()));
    }
}

/// <summary>Tercera revisión técnica del PR #32 · Persistencia fallida en PedidoServiceSimulado y cierre real de pestaña.</summary>
public class RevisionPr32TerceraRevisionTests
{
    [Fact]
    public async Task PedidoServiceSimulado_FalloAlGuardarPedido_RevierteMemoriaYReintentoConMismaClaveNoDuplica()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        c.Agregar("Lomo saltado");

        // 1. Falla GuardarAsync() del servidor simulado al registrar el pedido.
        local.AlmacenPedidosFallible.FallarEscrituras = true;
        var intentoFallido = await c.Envio.ConfirmarAsync();

        Assert.Equal(EstadoConfirmacion.Verificando, intentoFallido.Estado);
        Assert.NotNull(c.Envio.Pendiente);
        var claveOriginal = c.Envio.Pendiente!.ClaveIdempotencia;
        Assert.Equal(0, await local.PedidosEnServidorAsync());
        Assert.Empty((await c.Envio.ListarAsync()).Pedidos);
        Assert.Null(await local.AlmacenServidor.LeerAsync(PedidoServiceSimulado.Clave));

        // 2. Se recupera el almacenamiento y se reintenta con la MISMA Idempotency-Key: se registra 1 solo pedido (PED-0001).
        local.AlmacenPedidosFallible.FallarEscrituras = false;
        var reintento = await c.Envio.ReintentarAsync();

        Assert.Equal(EstadoConfirmacion.Enviado, reintento.Estado);
        Assert.NotNull(reintento.Pedido);
        Assert.Equal("DEMO-0001", reintento.Pedido!.Numero);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
        Assert.Null(c.Envio.Pendiente);

        // 3. Reenviar la misma clave directamente al servidor devuelve el mismo pedido sin duplicar.
        var solicitudOriginal = c.Pedidos.Envios.Last().Solicitud;
        var repetido = await local.Servidor.EnviarAsync(c.Contexto, solicitudOriginal, claveOriginal);
        Assert.Equal(EstadoEnvio.Registrado, repetido.Estado);
        Assert.True(repetido.Repetido);
        Assert.Equal(reintento.Pedido.Id, repetido.Pedido!.Id);
        Assert.Equal(1, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task PedidoServiceSimulado_FalloAlGuardarCobro_RevierteMemoriaYReintentoNoDuplica()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync("demo-m05");
        var pedido = await c.PedirAsync("Lomo saltado");

        // Falla GuardarAsync() al registrar el cobro.
        local.AlmacenPedidosFallible.FallarEscrituras = true;
        var claveCobro = Guid.NewGuid().ToString("N");
        var cobroFallido = await local.CobrarAsync(c.Contexto, ModalidadPago.Individual, [pedido.Id], c.Contexto.SesionComensalId, claveCobro);

        Assert.Equal(EstadoCobro.ErrorAlmacenamiento, cobroFallido.Estado);
        var consultado = await local.PedidoAsync(c, pedido.Id);
        Assert.Equal(EstadoPago.PendienteEnCaja, consultado.EstadoPago);
        Assert.Null(consultado.CobroNumero);

        // Al recuperarse, el reintento con la misma clave registra COBRO-0001 y un segundo reintento es idempotente.
        local.AlmacenPedidosFallible.FallarEscrituras = false;
        var cobroOk = await local.CobrarAsync(c.Contexto, ModalidadPago.Individual, [pedido.Id], c.Contexto.SesionComensalId, claveCobro);
        Assert.Equal(EstadoCobro.Registrado, cobroOk.Estado);
        Assert.Equal("COBRO-0001", cobroOk.CobroNumero);

        var cobroRepetido = await local.CobrarAsync(c.Contexto, ModalidadPago.Individual, [pedido.Id], c.Contexto.SesionComensalId, claveCobro);
        Assert.Equal(EstadoCobro.Registrado, cobroRepetido.Estado);
        Assert.True(cobroRepetido.Repetido);
        Assert.Equal("COBRO-0001", cobroRepetido.CobroNumero);
    }

    [Fact]
    public async Task PedidoServiceSimulado_FalloAlGuardarCambioDePrecio_RevierteCambiosAplicados()
    {
        var local = new LocalSimulado();
        var c = await local.CelularAsync(MesaServiceSimulado.TokenCambiaPrecio);
        c.Agregar("Lomo saltado");

        local.AlmacenPedidosFallible.FallarEscrituras = true;
        var fallo = await c.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, fallo.Estado);
        Assert.Equal(0, await local.PedidosEnServidorAsync());

        // Como se revirtió CambiosAplicados, al recuperarse el almacenamiento el escenario de cambio de precio vuelve a detectarse.
        local.AlmacenPedidosFallible.FallarEscrituras = false;
        var conCambio = await c.Envio.ReintentarAsync();
        Assert.Equal(EstadoConfirmacion.CartaCambiada, conCambio.Estado);
        Assert.Equal(0, await local.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task CierreRealDePestanaEnSimulacion_SinIdentidadVerificable_NoAtribuyeAvisoSoloPorMesaYNoGuardaCredenciales()
    {
        var local1 = new LocalSimulado();
        var tab1 = await local1.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        tab1.Agregar("Lomo saltado");

        // Envío con respuesta incierta: se guarda solo referencia no sensible en localStorage.
        var incierto = await tab1.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, incierto.Estado);

        var contenidoLocal = string.Join(" ", tab1.AlmacenLocal.Claves.Select(k => tab1.AlmacenLocal.LeerAsync(k).Result ?? ""));
        Assert.DoesNotContain("Lomo saltado", contenidoLocal, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(MesaServiceSimulado.TokenEnvioIncierto, contenidoLocal, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", contenidoLocal, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Bearer", contenidoLocal, StringComparison.OrdinalIgnoreCase);

        // Simula reabrir sin poder verificar la identidad previa en el servidor (solo sobrevive la referencia en localStorage,
        // pero el servidor asigna una nueva sesión de comensal en la misma mesa): NO atribuye ni bloquea solo por coincidir la mesa.
        await tab1.AlmacenLocal.EliminarAsync(MesaState.ClaveIdentidadesLocal);
        var local2 = new LocalSimulado(local1.Reloj.GetUtcNow());
        var tab2 = await tab1.CerrarPestanaEnSimulacionAsync(local2, MesaServiceSimulado.TokenEnvioIncierto);

        Assert.NotEqual(tab1.Contexto.ClaveComensal, tab2.Contexto.ClaveComensal);
        Assert.Null(tab2.Envio.AvisoTrasCierre);
        Assert.Equal(0, await local2.PedidosEnServidorAsync());
    }

    [Fact]
    public async Task AvisoTrasCierre_DispositivoCompartido_OtroComensalNoVeNiBorraAvisoDeA_YPuedePedir()
    {
        var local = new LocalSimulado();
        var localCompartido = new AlmacenLocalMemoria();

        // Comensal A tiene un envío incierto en la mesa (deja su referencia en localStorage compartido).
        var comensalA = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto, localCompartido);
        comensalA.Agregar("Lomo saltado");
        Assert.Equal(EstadoConfirmacion.Verificando, (await comensalA.Envio.ConfirmarAsync()).Estado);
        var claveA = comensalA.Envio.Pendiente!.ClaveIdempotencia;

        // Comensal B entra a la misma mesa en el mismo dispositivo (mismo localStorage, distinta sesión de comensal).
        var comensalB = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto, localCompartido, nuevaIdentidad: true);
        Assert.Equal(comensalA.Contexto.ClaveMesa, comensalB.Contexto.ClaveMesa);
        Assert.Equal(comensalA.Contexto.SesionMesaId, comensalB.Contexto.SesionMesaId);
        Assert.NotEqual(comensalA.Contexto.SesionComensalId, comensalB.Contexto.SesionComensalId);

        // B NO ve el aviso de A, NO queda bloqueado para pedir y al pedir NO borra el aviso de A.
        Assert.Null(comensalB.Envio.AvisoTrasCierre);
        comensalB.Agregar("Chicha morada");
        var envioB = await comensalB.Envio.ConfirmarAsync();
        Assert.Equal(EstadoConfirmacion.Verificando, envioB.Estado); // TokenEnvioIncierto falla en red la 1ra vez
        Assert.Equal(EstadoConfirmacion.Enviado, (await comensalB.Envio.ReintentarAsync()).Estado);

        // Incluso si B intenta descartar, el aviso de A sigue intacto y A lo recupera al reabrir con su identidad vigente.
        await comensalB.Envio.DescartarAvisoTrasCierreAsync();
        var reabiertoA = await comensalA.CerrarYReabrirConIdentidadAsync(comensalA.Contexto.Token, comensalA.Contexto.Identidad!);
        Assert.NotNull(reabiertoA.Envio.AvisoTrasCierre);
        Assert.Equal(claveA, reabiertoA.Envio.AvisoTrasCierre!.ClaveIdempotencia);
        Assert.Equal(2, await local.PedidosEnServidorAsync()); // 1 de A + 1 de B; sin reenvío automático ni duplicados.
    }

    [Fact]
    public async Task AvisoTrasCierre_DispositivoCompartido_DescartarDeBConservaAvisoDeA_YARecuperaSinReenvioAutomatico()
    {
        var local = new LocalSimulado();
        var localCompartido = new AlmacenLocalMemoria();

        // A y B tienen envíos inciertos en la misma mesa y atención, compartiendo localStorage.
        var comensalA = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto, localCompartido);
        comensalA.Agregar("Lomo saltado");
        Assert.Equal(EstadoConfirmacion.Verificando, (await comensalA.Envio.ConfirmarAsync()).Estado);
        var claveA = comensalA.Envio.Pendiente!.ClaveIdempotencia;

        var comensalB = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto, localCompartido, nuevaIdentidad: true);
        comensalB.Agregar("Causa limeña");
        Assert.Equal(EstadoConfirmacion.Verificando, (await comensalB.Envio.ConfirmarAsync()).Estado);
        var claveB = comensalB.Envio.Pendiente!.ClaveIdempotencia;

        // Ambos cierran su pestaña y reabren con su respectiva identidad vigente.
        var reabiertoB = await comensalB.CerrarYReabrirConIdentidadAsync(comensalB.Contexto.Token, comensalB.Contexto.Identidad!);
        Assert.NotNull(reabiertoB.Envio.AvisoTrasCierre);
        Assert.Equal(claveB, reabiertoB.Envio.AvisoTrasCierre!.ClaveIdempotencia);

        // B descarta SU aviso: se elimina solo el de B y se conserva intacto el de A.
        await reabiertoB.Envio.DescartarAvisoTrasCierreAsync();
        Assert.Null(reabiertoB.Envio.AvisoTrasCierre);

        var reabiertoA = await comensalA.CerrarYReabrirConIdentidadAsync(comensalA.Contexto.Token, comensalA.Contexto.Identidad!);
        Assert.NotNull(reabiertoA.Envio.AvisoTrasCierre);
        Assert.Equal(claveA, reabiertoA.Envio.AvisoTrasCierre!.ClaveIdempotencia);
        Assert.Equal(2, await local.PedidosEnServidorAsync()); // Nunca reenvía automáticamente ni duplica.

        // A descarta su aviso y ya queda limpio.
        await reabiertoA.Envio.DescartarAvisoTrasCierreAsync();
        Assert.Null(reabiertoA.Envio.AvisoTrasCierre);
    }

    [Fact]
    public async Task CierreRealDePestana_NuevaAtencionTrasCierreEnCaja_NoHeredaAvisoNiDatos()
    {
        var local = new LocalSimulado();
        var tab1 = await local.CelularAsync(MesaServiceSimulado.TokenEnvioIncierto);
        tab1.Agregar("Causa limeña");
        Assert.Equal(EstadoConfirmacion.Verificando, (await tab1.Envio.ConfirmarAsync()).Estado);

        // Caja cierra la atención y limpia las referencias locales de la mesa.
        await local.Mesas.CerrarAtencionAsync(tab1.Contexto.SucursalId, tab1.Contexto.MesaId);
        await tab1.Envio.LimpiarReferenciasDeMesaAsync(tab1.Contexto.ClaveMesa);

        var nuevaAtencion = await tab1.CerrarYReabrirNavegadorAsync(MesaServiceSimulado.TokenEnvioIncierto);
        Assert.Null(nuevaAtencion.Envio.AvisoTrasCierre);
        Assert.Empty((await nuevaAtencion.Envio.ListarAsync()).Pedidos);
        Assert.NotEqual(tab1.Contexto.SesionMesaId, nuevaAtencion.Contexto.SesionMesaId);
    }
}
