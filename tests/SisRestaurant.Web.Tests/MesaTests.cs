using SisRestaurant.Web.Models;
using SisRestaurant.Web.Services;
using Xunit;

namespace SisRestaurant.Web.Tests;

/// <summary>Acceso por QR (adaptador simulado): sede, salón, mesa, errores y vencimiento de la sesión.</summary>
public class MesaTests
{
    private static readonly DateTimeOffset Inicio = new(2026, 12, 15, 23, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("demo-m01", 1)]
    [InlineData("DEMO-M05", 5)]
    [InlineData("  demo-m03 ", 3)]
    public async Task TokenDemoValido_DevuelveSedeSalonYMesa(string token, int numero)
    {
        var resultado = await new MesaServiceSimulado().ValidarAsync(token);

        Assert.Equal(EstadoQr.Valido, resultado.Estado);
        var contexto = Assert.IsType<ContextoMesa>(resultado.Contexto);
        Assert.Equal(numero, contexto.Numero);
        Assert.Equal("Sede Centro", contexto.Sede);
        Assert.Equal(SedesDemo.Centro.Id, contexto.SucursalId);
        Assert.Equal("Salón principal", contexto.Salon);
        Assert.True(contexto.EsCompleto);
    }

    [Fact]
    public async Task MismaMesa5EnDosSedes_SonMesasDistintas()
    {
        var servicio = new MesaServiceSimulado();
        var centro = (await servicio.ValidarAsync("demo-m05")).Contexto!;
        var norte = (await servicio.ValidarAsync("norte-m05")).Contexto!;

        Assert.Equal(5, centro.Numero);
        Assert.Equal(5, norte.Numero);
        Assert.Equal("Sede Norte", norte.Sede);
        Assert.Equal("Terraza", norte.Salon);
        Assert.NotEqual(centro.SucursalId, norte.SucursalId);
        Assert.NotEqual(centro.MesaId, norte.MesaId);
        Assert.NotEqual(centro.Clave, norte.Clave);
    }

    [Theory]
    [InlineData("", EstadoQr.Invalido)]
    [InlineData(null, EstadoQr.Invalido)]
    [InlineData("xyz", EstadoQr.Invalido)]
    [InlineData("demo-m99", EstadoQr.Invalido)]
    [InlineData("demo-revocado", EstadoQr.Revocado)]
    [InlineData("DEMO-VENCIDO", EstadoQr.Vencido)]
    [InlineData("demo-sin-conexion", EstadoQr.SinConexion)]
    public async Task TokenConError_DevuelveElEstadoSinContexto(string? token, EstadoQr esperado)
    {
        var resultado = await new MesaServiceSimulado().ValidarAsync(token);

        Assert.Equal(esperado, resultado.Estado);
        Assert.Null(resultado.Contexto);
    }

    [Fact]
    public void ResultadoValido_SinContexto_NoSePuedeCrear()
    {
        Assert.Throws<ArgumentException>(() => ResultadoValidacionMesa.Error(EstadoQr.Valido));
    }

    [Fact]
    public async Task Sesion_VenceSegunLaDuracionConfigurada()
    {
        var reloj = new RelojFalso(Inicio);
        var servicio = new MesaServiceSimulado(reloj, TimeSpan.FromMinutes(30));
        var estado = new MesaState(new SesionAlmacenMemoria(), reloj);
        await estado.InicializarAsync();

        await estado.EstablecerAsync((await servicio.ValidarAsync("demo-m02")).Contexto!);
        Assert.Equal(Inicio.AddMinutes(30), estado.Contexto!.VenceUtc);
        Assert.True(estado.SesionVigente);

        reloj.Avanzar(TimeSpan.FromMinutes(29));
        Assert.True(estado.SesionVigente);
        Assert.Equal(TimeSpan.FromMinutes(1), estado.TiempoRestante);

        reloj.Avanzar(TimeSpan.FromMinutes(1));
        Assert.False(estado.SesionVigente);
        Assert.Equal(TimeSpan.Zero, estado.TiempoRestante);
    }

    [Fact]
    public async Task TokenDeSesionCorta_VenceEnUnMinuto()
    {
        var reloj = new RelojFalso(Inicio);
        var contexto = (await new MesaServiceSimulado(reloj).ValidarAsync(MesaServiceSimulado.TokenSesionCorta)).Contexto!;

        Assert.Equal(Inicio + MesaServiceSimulado.DuracionSesionCorta, contexto.VenceUtc);
        Assert.Equal(4, contexto.Numero);
    }

    [Fact]
    public async Task SinMesa_LaSesionNoEstaVigente()
    {
        var estado = new MesaState(new SesionAlmacenMemoria());
        await estado.InicializarAsync();

        Assert.Null(estado.Contexto);
        Assert.False(estado.SesionVigente);
    }

    [Fact]
    public async Task MesaState_ConservaLaMesaEntrePantallasYRecargas()
    {
        var almacen = new SesionAlmacenMemoria();
        var estado = new MesaState(almacen);
        await estado.InicializarAsync();
        Assert.Null(estado.Contexto);

        var contexto = (await new MesaServiceSimulado().ValidarAsync("norte-m05")).Contexto!;
        await estado.EstablecerAsync(contexto);

        var recargado = new MesaState(almacen);
        await recargado.InicializarAsync();
        Assert.Equal(contexto, recargado.Contexto);

        await recargado.LimpiarAsync();
        Assert.Null(recargado.Contexto);
    }

    [Theory]
    [InlineData("""{"Token":"demo-m05","Numero":5,"Salon":"Salón principal","SesionActiva":true}""")]
    [InlineData("{no es json")]
    public async Task MesaState_DescartaContextosDeLaFase1OCorruptos(string guardado)
    {
        var almacen = new SesionAlmacenMemoria();
        await almacen.GuardarAsync(MesaState.Clave, guardado);
        var estado = new MesaState(almacen);

        await estado.InicializarAsync();

        Assert.Null(estado.Contexto);
    }

    [Fact]
    public void AccesosDemo_IncluyenAmbasSedesYLosCasosDeError()
    {
        var tokens = MesaServiceSimulado.Accesos.Select(a => a.Token).ToList();

        Assert.Contains("demo-m05", tokens);
        Assert.Contains("norte-m05", tokens);
        Assert.Contains(MesaServiceSimulado.TokenRevocado, tokens);
        Assert.Contains(MesaServiceSimulado.TokenVencido, tokens);
        Assert.Contains(MesaServiceSimulado.TokenSinConexion, tokens);
        Assert.Equal(tokens.Count, tokens.Distinct().Count());
    }

    [Theory]
    [InlineData(EstadoQr.Invalido, false)]
    [InlineData(EstadoQr.Revocado, false)]
    [InlineData(EstadoQr.Vencido, false)]
    [InlineData(EstadoQr.SinConexion, true)]
    public void MensajesQr_CadaErrorTieneTextoPropio_YSoloLaRedSeReintenta(EstadoQr estado, bool reintentar)
    {
        Assert.False(string.IsNullOrWhiteSpace(MensajesQr.Titulo(estado)));
        Assert.False(string.IsNullOrWhiteSpace(MensajesQr.Detalle(estado)));
        Assert.Equal(reintentar, MensajesQr.PermiteReintentar(estado));
    }

    [Fact]
    public void MensajesQr_TitulosDistintosPorError()
    {
        EstadoQr[] errores = [EstadoQr.Invalido, EstadoQr.Revocado, EstadoQr.Vencido, EstadoQr.SinConexion];

        Assert.Equal(errores.Length, errores.Select(MensajesQr.Titulo).Distinct().Count());
    }
}
