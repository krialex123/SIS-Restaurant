using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PosCafeteria.Dominio;
using Xunit;

namespace PosCafeteria.Tests;

public sealed class RevisionFinalPr33Fase1Tests
{
    private static MesaPrototipo M04() =>
        Assert.Single(SalonesMesasSimulacion.CrearMesasDemo(), m => m.EtiquetaMesa == "M-04");

    private static string? RaizPresentacion()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "presentacion", "MesasWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    // ---------- Punto 1: selección de pedidos individuales ----------

    [Fact]
    public void M04_DistinguePuedeSeleccionarseDeEstaSeleccionado()
    {
        var m04 = M04();
        var sel = new SeleccionCobroSimulada(m04.PedidosEfectivos);

        var p101 = Assert.Single(m04.PedidosEfectivos, p => p.Codigo == "P-101");
        Assert.False(p101.PuedeSeleccionarseParaCobro);
        Assert.False(sel.EstaSeleccionado("P-101"));

        foreach (var codigo in new[] { "P-102", "P-103", "P-104", "P-105" })
        {
            Assert.True(sel.PuedeSeleccionarse(codigo));
            Assert.True(sel.EstaSeleccionado(codigo));
        }

        Assert.Equal(156.00m, sel.ImporteSeleccionado);
    }

    [Fact]
    public void M04_PedidoPagadoNuncaPuedeSeleccionarseNiPorCodigo()
    {
        var sel = new SeleccionCobroSimulada(M04().PedidosEfectivos, seleccionarPendientesPorDefecto: false);
        Assert.False(sel.EstablecerSeleccion("P-101", true));
        Assert.False(sel.EstaSeleccionado("P-101"));
        sel.MarcarTodosLosPendientes();
        Assert.False(sel.EstaSeleccionado("P-101"));
        Assert.DoesNotContain(sel.PedidosSeleccionados, p => p.Codigo == "P-101");
    }

    [Fact]
    public void M04_ParcialP103_SumaSoloSaldoRestante_YDesmarcarTodosDaCero()
    {
        var m04 = M04();
        var sel = new SeleccionCobroSimulada(m04.PedidosEfectivos, seleccionarPendientesPorDefecto: false);

        Assert.True(sel.EstablecerSeleccion("P-103", true));
        Assert.Equal(14.00m, sel.ImporteSeleccionado);

        Assert.True(sel.EstablecerSeleccion("P-104", true));
        Assert.Equal(62.00m, sel.ImporteSeleccionado);

        Assert.True(sel.EstablecerSeleccion("P-103", false));
        Assert.Equal(48.00m, sel.ImporteSeleccionado);

        sel.MarcarTodosLosPendientes();
        Assert.Equal(156.00m, sel.ImporteSeleccionado);
        Assert.Equal(4, sel.CantidadSeleccionados);

        sel.DesmarcarTodos();
        Assert.Equal(0.00m, sel.ImporteSeleccionado);
        Assert.Equal(0, sel.CantidadSeleccionados);

        var resumen = SalonesMesasSimulacion.CalcularResumen(m04, sel);
        Assert.Equal(202.00m, resumen.ConsumoTotal);
        Assert.Equal(46.00m, resumen.Pagado);
        Assert.Equal(156.00m, resumen.SaldoPendiente);
        Assert.Equal(0.00m, resumen.ImporteSeleccionado);
    }

    [Fact]
    public void Xaml_UsaSeleccionEditableTwoWayYExcluyePagados()
    {
        var raiz = RaizPresentacion();
        if (raiz is null) return;
        var xaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MesasWindow.xaml"));
        Assert.Contains(@"IsChecked=""{Binding EstaSeleccionadoParaCobro, Mode=TwoWay", xaml);
        Assert.Contains(@"IsEnabled=""{Binding PuedeSeleccionarseParaCobro}""", xaml);
        Assert.DoesNotContain("SeleccionableParaCobro", xaml);
        Assert.Contains("Seleccionado para cobrar", xaml);
        Assert.Contains("Saldo pendiente", xaml);
        Assert.Contains("Consumo total", xaml);
    }

    // ---------- Punto 2: filtros y selección ----------

    [Fact]
    public void Filtro_ConservaSeleccionSiLaMesaSigueEnElResultado()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        var filtradas = SalonesMesasSimulacion.FiltrarMesas(mesas, "Salón Principal", "Todos");
        var r = SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(filtradas, "M-04");
        Assert.True(r.SeleccionConservada);
        Assert.Equal("M-04", r.MesaSeleccionada!.EtiquetaMesa);
        Assert.False(r.SinResultados);
    }

    [Fact]
    public void Filtro_LimpiaSeleccionSiLaMesaQuedaFuera_YNoMuestraOtroSalon()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        var terraza = SalonesMesasSimulacion.FiltrarMesas(mesas, "Terraza", "Todos");
        var r = SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(terraza, "M-04");
        Assert.Null(r.MesaSeleccionada);
        Assert.False(r.SeleccionConservada);
        Assert.False(r.SinResultados);
        Assert.Equal(SalonesMesasSimulacion.MensajeSinMesaSeleccionada, r.Mensaje);

        var ocupadas = SalonesMesasSimulacion.FiltrarMesas(mesas, "Todos", "Disponible");
        var r2 = SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(ocupadas, "M-04");
        Assert.Null(r2.MesaSeleccionada);
    }

    [Fact]
    public void Filtro_SinResultados_InformaEstadoVacio()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        var vacio = SalonesMesasSimulacion.FiltrarMesas(mesas, "Segundo Piso", "Reservada");
        Assert.Empty(vacio);
        var r = SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(vacio, "M-04");
        Assert.True(r.SinResultados);
        Assert.Null(r.MesaSeleccionada);
        Assert.Equal(SalonesMesasSimulacion.MensajeSinResultados, r.Mensaje);
    }

    [Fact]
    public void Filtro_CambiosConsecutivosDeSalonYEstado()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        string? seleccion = "M-04";

        foreach (var (salon, estado, esperado) in new (string, string, string?)[]
        {
            ("Todos", "Todos", "M-04"),
            ("Salón Principal", "Ocupada", "M-04"),
            ("Salón Principal", "Disponible", null),
            ("Salón Principal", "Todos", null),
            ("Terraza", "Todos", null),
            ("Todos", "Pago parcial", null),
        })
        {
            var filtradas = SalonesMesasSimulacion.FiltrarMesas(mesas, salon, estado);
            var r = SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(filtradas, seleccion);
            Assert.Equal(esperado, r.MesaSeleccionada?.EtiquetaMesa);
            seleccion = r.MesaSeleccionada?.EtiquetaMesa;
            if (salon == "Salón Principal" && estado == "Todos")
                seleccion = "M-02"; // el usuario selecciona otra mesa del listado
        }

        // Tras seleccionar M-02, volver a "Todos" conserva M-02.
        var todas = SalonesMesasSimulacion.FiltrarMesas(mesas, "Todos", "Todos");
        Assert.Equal("M-02", SalonesMesasSimulacion.ResolverSeleccionTrasFiltro(todas, "M-02").MesaSeleccionada!.EtiquetaMesa);
    }

    // ---------- Punto 3: consistencia de estados ----------

    [Fact]
    public void T05_DisponibleSinPedidoYSinConsumo_TienePagoSinConsumo()
    {
        var t05 = Assert.Single(SalonesMesasSimulacion.CrearMesasDemo(), m => m.EtiquetaMesa == "T-05");
        Assert.Equal(EstadoOcupacionMesa.Disponible, t05.Ocupacion);
        Assert.Equal(EstadoPreparacionMesa.SinPedido, t05.Preparacion);
        Assert.Equal(0m, t05.Consumo);
        Assert.Equal(EstadoPagoMesa.SinConsumo, t05.Pago);
        Assert.Equal("Sin consumo", t05.EstadoPago);
    }

    [Fact]
    public void TodasLasMesasSimuladas_SonConsistentes()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        Assert.Equal(12, mesas.Count);
        var errores = SalonesMesasSimulacion.ValidarConsistenciaSalones(mesas);
        Assert.Empty(errores);
    }

    [Fact]
    public void Validador_DetectaCombinacionesContradictorias()
    {
        var pagadoDisponible = new MesaPrototipo(5, "Terraza", 4, EstadoOcupacionMesa.Disponible, EstadoQrMesa.Inactivo, 0m, "T-05", EstadoPreparacionMesa.SinPedido, EstadoPagoMesa.Pagado);
        Assert.NotEmpty(SalonesMesasSimulacion.ValidarConsistenciaMesa(pagadoDisponible));

        var pagadoConSaldo = new MesaPrototipo(20, "Terraza", 4, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.Activo, 50m, "X-20", EstadoPreparacionMesa.Listo, EstadoPagoMesa.Pagado,
            [new PedidoComensalDemo("P-1", "Ana", "Plato", 50m, 20m, false)]);
        Assert.Contains(SalonesMesasSimulacion.ValidarConsistenciaMesa(pagadoConSaldo), e => e.Contains("saldo pendiente"));

        var consumoDistinto = new MesaPrototipo(21, "Terraza", 4, EstadoOcupacionMesa.Ocupada, EstadoQrMesa.Activo, 99m, "X-21", EstadoPreparacionMesa.Listo, EstadoPagoMesa.PendienteCobro,
            [new PedidoComensalDemo("P-1", "Ana", "Plato", 50m, 0m, false)]);
        Assert.Contains(SalonesMesasSimulacion.ValidarConsistenciaMesa(consumoDistinto), e => e.Contains("distinto de la suma"));
    }

    [Fact]
    public void M04_TarjetaYDetalleCoincidenEnImportesComensalesYPedidos()
    {
        var m04 = M04();
        Assert.Equal(m04.Consumo, m04.PedidosEfectivos.Sum(p => p.Total));
        Assert.Equal(5, m04.CantidadPedidos);
        Assert.Equal(4, m04.CantidadComensales);
        Assert.Equal(m04.TotalConsumoEfectivo - m04.TotalPagadoEfectivo, m04.SaldoPendienteEfectivo);
    }

    // ---------- Punto 4: coherencia con el boceto de caja ----------

    [Fact]
    public void CuentaCaja_DeM04_RepresentaLaMismaCuentaYSeleccion()
    {
        var m04 = M04();
        var sel = new SeleccionCobroSimulada(m04.PedidosEfectivos);
        var cuenta = SalonesMesasSimulacion.CrearCuentaCaja(m04, sel);

        Assert.False(cuenta.EsCuentaPorDefecto);
        Assert.Equal("M-04", cuenta.CodigoMesa);
        Assert.Equal(m04.SalonNombre, cuenta.SalonNombre);
        Assert.Equal(4, cuenta.CantidadComensales);
        Assert.Equal(5, cuenta.CantidadPedidos);
        Assert.Equal(202.00m, cuenta.ConsumoTotal);
        Assert.Equal(46.00m, cuenta.Pagado);
        Assert.Equal(156.00m, cuenta.SaldoPendiente);
        Assert.Equal(156.00m, cuenta.ImporteSeleccionado);
        Assert.Equal(5, cuenta.Pedidos.Count);
        Assert.Contains(cuenta.Pedidos, p => p.Codigo == "P-101" && !p.PuedeSeleccionarseParaCobro && !p.EstaSeleccionadoParaCobro);
        Assert.Contains(cuenta.Pedidos, p => p.Codigo == "P-103" && p.SaldoPendiente == 14.00m && p.EstaSeleccionadoParaCobro);

        sel.DesmarcarTodos();
        sel.EstablecerSeleccion("P-103", true);
        var parcial = SalonesMesasSimulacion.CrearCuentaCaja(m04, sel);
        Assert.Equal(14.00m, parcial.ImporteSeleccionado);
        Assert.Equal(["P-103"], parcial.PedidosSeleccionados);
        Assert.Equal(156.00m, parcial.SaldoPendiente);
    }

    [Fact]
    public void CuentaCaja_PorDefecto_EsM04_YMesaSinPedidosUsaSuSaldo()
    {
        var defecto = SalonesMesasSimulacion.CrearCuentaCajaPorDefecto();
        Assert.True(defecto.EsCuentaPorDefecto);
        Assert.Equal("M-04", defecto.CodigoMesa);
        Assert.Equal(156.00m, defecto.SaldoPendiente);

        var m02 = Assert.Single(SalonesMesasSimulacion.CrearMesasDemo(), m => m.EtiquetaMesa == "M-02");
        var cuenta = SalonesMesasSimulacion.CrearCuentaCaja(m02, null);
        Assert.Equal("M-02", cuenta.CodigoMesa);
        Assert.Equal(84.50m, cuenta.SaldoPendiente);
        Assert.Equal(84.50m, cuenta.ImporteSeleccionado);
    }

    [Fact]
    public void BocetosYMesas_NoReferencianSqliteNiServicios()
    {
        var raiz = RaizPresentacion();
        if (raiz is null) return;
        foreach (var rel in new[]
        {
            "src/presentacion/MesasWindow.xaml.cs",
            "src/presentacion/bocetos/CajaBocetoWindow.xaml.cs",
            "src/presentacion/bocetos/CatalogoBocetoWindow.xaml.cs",
            "src/presentacion/Modelos/SalonesMesasPresentacion.cs",
            "src/dominio/SalonesMesasSimulacion.cs"
        })
        {
            var texto = File.ReadAllText(Path.Combine(raiz, rel));
            foreach (var prohibido in new[] { "Sqlite", "DbContext", "RUTA_DB", "SaveChanges", "Infraestructura", "File.", "Directory." })
                Assert.DoesNotContain(prohibido, texto);
        }

        var mesasCs = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MesasWindow.xaml.cs"));
        Assert.Contains("new CajaBocetoWindow(cuenta)", mesasCs);
        Assert.Contains("ResolverSeleccionTrasFiltro", mesasCs);

        var dominio = File.ReadAllText(Path.Combine(raiz, "src", "dominio", "SalonesMesasSimulacion.cs"));
        Assert.DoesNotContain("#", dominio);
        Assert.DoesNotContain("Brush", dominio);
        Assert.DoesNotContain("S/ ", dominio);
    }

    [Fact]
    public void DemoMesas_AceptaTamanoOpcional()
    {
        var raiz = RaizPresentacion();
        if (raiz is null) return;
        var app = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "App.xaml.cs"));
        var mesas = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MesasWindow.xaml.cs"));
        Assert.Contains("MesasWindow.LeerTamanoDemo(args)", app);
        Assert.Contains("--tamano", mesas);
    }
}
