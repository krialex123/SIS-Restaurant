using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;
using PosCafeteria.Infraestructura.Servicios;
using Xunit;

namespace PosCafeteria.Tests;

/// <summary>
/// Validaciones funcionales del punto 6 de la revisión final del PR #33 sobre
/// copias temporales de la base demo del PR #42 (se eliminan al terminar).
/// </summary>
public sealed class ValidacionesSqliteRevisionFinalPr33Tests
{
    private sealed class BaseDemoTemporal : IDisposable
    {
        public string Directorio { get; } = Path.Combine(Path.GetTempPath(), "sis-demo-pr33-" + Guid.NewGuid().ToString("N"));
        public string Ruta { get; }
        public System.Collections.Generic.Dictionary<string, string> Claves { get; }

        public BaseDemoTemporal()
        {
            Directory.CreateDirectory(Directorio);
            Claves = DatosHistoricosDemo.Crear(Path.Combine(Directorio, "demo"));
            Ruta = Path.Combine(Directorio, "demo", "pos-demo.db");
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(Directorio)) Directory.Delete(Directorio, true);
        }
    }

    private static async Task<SesionUsuarioDto> LoginAsync(AutenticacionServicio auth, BaseDemoTemporal b, string usuario = "cajero1")
    {
        var r = await auth.IniciarSesionAsync(new CredencialesIngreso(usuario, b.Claves[usuario]));
        Assert.True(r.Exitoso, r.Error?.Mensaje);
        return r.Valor!;
    }

    private static (int ventas, int movCaja, int movStock, int clientes) Conteos(string ruta)
    {
        using var ctx = ConexionSqlite.CrearContexto(ruta);
        return (ctx.Ventas.Count(), ctx.MovimientosCaja.Count(), ctx.MovimientosStock.Count(), ctx.Clientes.Count());
    }

    [Fact]
    public async Task ClienteDemo_SeRegistraYSeConsulta_InclusoTrasReabrir()
    {
        using var b = new BaseDemoTemporal();
        int id;
        var clientes = new ClienteSqliteServicio(b.Ruta);
        var alta = await clientes.GestionarClienteAsync(new GestionarClienteRequest(null, "Dni", "70000001", "Cliente Demo PR33", "999000111", null, null));
        Assert.True(alta.Exitoso, alta.Error?.Mensaje);
        id = alta.Valor!.Id;

        var consulta = await new ClienteSqliteServicio(b.Ruta).BuscarDniAsync("70000001");
        Assert.True(consulta.Exitoso, consulta.Error?.Mensaje);
        Assert.Equal(id, consulta.Valor!.Id);
        Assert.Equal("Cliente Demo PR33", consulta.Valor.Nombre);

        SqliteConnection.ClearAllPools();
        var trasReabrir = await new ClienteSqliteServicio(b.Ruta).BuscarDniAsync("70000001");
        Assert.Equal(id, trasReabrir.Valor!.Id);
        using var ctx = ConexionSqlite.CrearContexto(b.Ruta);
        Assert.Equal(501, ctx.Clientes.Count());
    }

    [Fact]
    public async Task ProductoSinStock_TallarinSaltado_NoPuedeVenderse()
    {
        using var b = new BaseDemoTemporal();
        using var ctx = ConexionSqlite.CrearContexto(b.Ruta);
        var auth = new AutenticacionServicio(ctx);
        var s = await LoginAsync(auth, b);
        var turno = await new AperturaCajaSqliteServicio(b.Ruta, auth).AbrirTurnoAsync(new AbrirTurnoRequest(s.UsuarioId, 100m), s);
        Assert.True(turno.Exitoso, turno.Error?.Mensaje);

        var tallarin = await ctx.Productos.SingleAsync(p => p.Nombre == "Tallarín saltado");
        Assert.Equal(0, tallarin.Stock);
        var ventasAntes = await ctx.Ventas.CountAsync();

        var cobro = new CobroLocalSqliteServicio(b.Ruta, auth);
        var r = await cobro.ConfirmarCobroLocalAsync(new CobroLocalRequest(Guid.NewGuid(), turno.Valor, null, false,
            [new LineaCobroLocal(tallarin.Id, 1, 20m)], 20m, new DatosCobroRequest("Efectivo", 0m, 0m, 20m, false)), s);

        Assert.False(r.Exitoso);
        Assert.Equal(ventasAntes, await ctx.Ventas.CountAsync());
        Assert.Equal(0, (await ctx.Productos.AsNoTracking().SingleAsync(p => p.Id == tallarin.Id)).Stock);
    }

    [Fact]
    public async Task CierreYReapertura_ConservaVentaMovimientosInventarioYCierre()
    {
        using var b = new BaseDemoTemporal();
        int ventaId, turnoId, chaufaId;
        int movCajaAntes;

        // Sesión 1: abrir caja S/100, egreso manual S/10, vender 2 chaufas en efectivo, entrada de stock +5, cerrar.
        {
            using var ctx = ConexionSqlite.CrearContexto(b.Ruta);
            var auth = new AutenticacionServicio(ctx);
            var s = await LoginAsync(auth, b);
            var caja = new AperturaCajaSqliteServicio(b.Ruta, auth);
            var turno = await caja.AbrirTurnoAsync(new AbrirTurnoRequest(s.UsuarioId, 100m), s);
            Assert.True(turno.Exitoso, turno.Error?.Mensaje);
            turnoId = turno.Valor;
            movCajaAntes = await ctx.MovimientosCaja.CountAsync();

            var egreso = await caja.RegistrarMovimientoCajaAsync(new RegistrarMovimientoCajaRequest(turnoId, s.UsuarioId, "Egreso", 10m, "compra demo"), s);
            Assert.True(egreso.Exitoso, egreso.Error?.Mensaje);

            var chaufa = await ctx.Productos.SingleAsync(p => p.Nombre == "Arroz chaufa de pollo");
            chaufaId = chaufa.Id;
            Assert.Equal(30, chaufa.Stock);
            var venta = await new CobroLocalSqliteServicio(b.Ruta, auth).ConfirmarCobroLocalAsync(new CobroLocalRequest(Guid.NewGuid(), turnoId, null, false,
                [new LineaCobroLocal(chaufaId, 2, 18m)], 36m, new DatosCobroRequest("Efectivo", 0m, 0m, 36m, false)), s);
            Assert.True(venta.Exitoso, venta.Error?.Mensaje);
            ventaId = venta.Valor!.VentaId;

            var arqueo = (await caja.ConsultarArqueoAsync(s)).Valor!;
            Assert.Equal(126.00m, arqueo.Esperado); // 100 - 10 + 36
            var cierre = await caja.CerrarTurnoAsync(new CerrarTurnoRequest(turnoId, s.UsuarioId, 126m), arqueo, s);
            Assert.True(cierre.Exitoso, cierre.Error?.Mensaje);
            Assert.Equal(0m, cierre.Valor!.Diferencia);
            auth.CerrarSesion(s.SesionId);
        }

        SqliteConnection.ClearAllPools();

        // Sesión 2: reapertura real de la misma base.
        {
            using var ctx = ConexionSqlite.CrearContexto(b.Ruta);
            Assert.Empty(ctx.Database.GetPendingMigrations());
            Assert.Equal(4001, await ctx.Ventas.CountAsync());
            Assert.True(await ctx.Ventas.AnyAsync(v => v.Id == ventaId));
            Assert.Equal(28, (await ctx.Productos.AsNoTracking().SingleAsync(p => p.Id == chaufaId)).Stock);
            Assert.True(await ctx.MovimientosStock.AnyAsync(m => m.ProductoId == chaufaId));
            Assert.Equal(movCajaAntes + 2, await ctx.MovimientosCaja.CountAsync());
            var cajaDb = await ctx.Cajas.SingleAsync(c => c.Id == turnoId);
            Assert.Equal(EstadoCaja.Cerrada, cajaDb.Estado);
            Assert.Equal(126.00m, cajaDb.TotalEsperado);
            Assert.Equal(0m, cajaDb.Diferencia);

            var auth = new AutenticacionServicio(ctx);
            var s = await LoginAsync(auth, b);
            Assert.Null((await new AperturaCajaSqliteServicio(b.Ruta, auth).ConsultarTurnoAsync(s)).Valor);
        }
    }

    [Fact]
    public async Task VariasVentasActivas_NoMezclanProductosClientesNiImportes()
    {
        using var b = new BaseDemoTemporal();
        using var ctx = ConexionSqlite.CrearContexto(b.Ruta);
        var auth = new AutenticacionServicio(ctx);
        var s = await LoginAsync(auth, b);
        var clientes = new ClienteSqliteServicio(b.Ruta);
        var c1 = (await clientes.GestionarClienteAsync(new GestionarClienteRequest(null, "Dni", "70000011", "Cliente Demo A", null, null, null))).Valor!;
        var c2 = (await clientes.GestionarClienteAsync(new GestionarClienteRequest(null, "Dni", "70000012", "Cliente Demo B", null, null, null))).Valor!;
        var chaufa = await ctx.Productos.SingleAsync(p => p.Nombre == "Arroz chaufa de pollo");
        var lomo = await ctx.Productos.SingleAsync(p => p.Nombre == "Lomo saltado");

        var borradores = new BorradoresLocalSqliteServicio(b.Ruta, auth);
        var a = await borradores.GuardarAsync(null, c1.Id, false, [new LineaCobroLocal(chaufa.Id, 2, 18m)], s);
        var bb = await borradores.GuardarAsync(null, c2.Id, true, [new LineaCobroLocal(lomo.Id, 1, 24m)], s);
        Assert.True(a.Exitoso, a.Error?.Mensaje);
        Assert.True(bb.Exitoso, bb.Error?.Mensaje);
        Assert.NotEqual(a.Valor, bb.Valor);

        // Alternar: modificar solo la venta A.
        Assert.True((await borradores.GuardarAsync(a.Valor, c1.Id, false, [new LineaCobroLocal(chaufa.Id, 3, 18m)], s)).Exitoso);

        SqliteConnection.ClearAllPools();
        var lista = (await new BorradoresLocalSqliteServicio(b.Ruta, auth).ListarAsync(s)).Valor!;
        var da = Assert.Single(lista, x => x.Borrador.Id == a.Valor).Borrador;
        var db = Assert.Single(lista, x => x.Borrador.Id == bb.Valor).Borrador;

        Assert.Equal(c1.Id, da.ClienteId);
        Assert.Equal(c2.Id, db.ClienteId);
        var la = Assert.Single(da.Lineas);
        var lb = Assert.Single(db.Lineas);
        Assert.Equal(chaufa.Id, la.ProductoId);
        Assert.Equal(3, la.Cantidad);
        Assert.Equal(lomo.Id, lb.ProductoId);
        Assert.Equal(1, lb.Cantidad);
        Assert.Equal(54m, da.ConsumoBruto);
        Assert.Equal(24m, db.ConsumoBruto);
    }

    [Fact]
    public void SimulacionDeSalonesMesasYBocetos_NoModificaSqlite()
    {
        using var b = new BaseDemoTemporal();
        var antes = Conteos(b.Ruta);
        var stockAntes = StockTotal(b.Ruta);

        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        foreach (var salon in mesas.Select(m => m.SalonNombre).Distinct().Append("Todos"))
            foreach (var estado in SalonesMesasSimulacion.FiltrosEstado)
            {
                var f = SalonesMesasSimulacion.FiltrarMesas(mesas, salon, estado);
                SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(f, "M-04");
            }
        var m04 = mesas.Single(m => m.EtiquetaMesa == "M-04");
        var sel = new SeleccionCobroSimulada(m04.PedidosEfectivos);
        sel.EstablecerSeleccion("P-103", false);
        sel.DesmarcarTodos();
        SalonesMesasSimulacion.CrearCuentaCaja(m04, sel);
        SalonesMesasSimulacion.CrearCuentaCajaPorDefecto();
        Assert.Empty(SalonesMesasSimulacion.ValidarConsistenciaSalones(mesas));

        SqliteConnection.ClearAllPools();
        Assert.Equal(antes, Conteos(b.Ruta));
        Assert.Equal(stockAntes, StockTotal(b.Ruta));
    }

    private static int StockTotal(string ruta)
    {
        using var ctx = ConexionSqlite.CrearContexto(ruta);
        return ctx.Productos.AsNoTracking().ToList().Sum(p => p.Stock);
    }
}
