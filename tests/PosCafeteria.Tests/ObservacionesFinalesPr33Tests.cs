using System;
using System.IO;
using System.Linq;
using PosCafeteria.Dominio;
using Xunit;

namespace PosCafeteria.Tests;

/// <summary>Observaciones finales de Alexander sobre 846d539 (PR #33): selección sincronizada, mesas sin desglose y ajuste responsivo.</summary>
public sealed class ObservacionesFinalesPr33Tests
{
    private static MesaPrototipo Mesa(string codigo) =>
        Assert.Single(SalonesMesasSimulacion.CrearMesasDemo(), m => m.EtiquetaMesa == codigo);

    private static string Moneda(decimal v) => "S/ " + v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    // ---------- Bloque 2: M-04 y resumen inferior ----------

    [Fact]
    public void M04_SeleccionYResumenInferior_Sincronizados()
    {
        var m04 = Mesa("M-04");
        var sel = new SeleccionCobroSimulada(m04.PedidosEfectivos);

        void Verificar(decimal esperado)
        {
            var resumen = SalonesMesasSimulacion.CalcularResumen(m04, sel);
            var barra = SalonesMesasSimulacion.CrearResumenBarraSeleccion(m04, sel)!;
            var cuenta = SalonesMesasSimulacion.CrearCuentaCaja(m04, sel);

            Assert.Equal(esperado, resumen.ImporteSeleccionado);
            Assert.Equal(esperado, barra.ImporteSeleccionado);
            Assert.Equal(esperado, cuenta.ImporteSeleccionado);
            Assert.Equal(202.00m, barra.ConsumoTotal);
            Assert.Equal(46.00m, barra.Pagado);
            Assert.Equal(156.00m, barra.SaldoPendiente);
            Assert.Contains("Seleccionado para cobrar: " + Moneda(esperado), TextoBarra(barra));
        }

        Verificar(156.00m); // todos los pendientes marcados

        sel.DesmarcarTodos();
        Verificar(0.00m);

        Assert.True(sel.EstablecerSeleccion("P-104", true));
        Assert.True(sel.EstablecerSeleccion("P-102", true));
        Verificar(88.00m);

        Assert.False(sel.EstablecerSeleccion("P-101", true));
        Assert.False(sel.EstaSeleccionado("P-101"));
        Assert.False(Assert.Single(m04.PedidosEfectivos, p => p.Codigo == "P-101").PuedeSeleccionarseParaCobro);
        Verificar(88.00m);

        sel.DesmarcarTodos();
        Assert.True(sel.EstablecerSeleccion("P-103", true));
        Verificar(14.00m);
    }

    [Fact]
    public void ResumenInferior_SinMesa_EsNulo_YMesasSinDesgloseIndicanCriterio()
    {
        Assert.Null(SalonesMesasSimulacion.CrearResumenBarraSeleccion(null, null));
        var m02 = SalonesMesasSimulacion.CrearResumenBarraSeleccion(Mesa("M-02"), null)!;
        Assert.True(m02.EsCuentaCompletaSinDesglose);
        Assert.False(m02.TienePedidosIndividuales);
        var m01 = SalonesMesasSimulacion.CrearResumenBarraSeleccion(Mesa("M-01"), null)!;
        Assert.False(m01.EsCuentaCompletaSinDesglose);
    }

    [Fact]
    public void MesasWindow_SincronizaTxtSeleccionEnCadaCambioDeSeleccion()
    {
        var raiz = Raiz();
        if (raiz is null) return;
        var cs = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MesasWindow.xaml.cs"));
        Assert.Contains("_detalle.SeleccionCambiada += (_, _) => ActualizarTextosSeleccion();", cs);
        var vm = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "Modelos", "SalonesMesasPresentacion.cs"));
        Assert.Contains("SeleccionCambiada?.Invoke(this, EventArgs.Empty);", vm);
    }

    // ---------- Bloque 3: mesas sin pedidos individuales ----------

    [Theory]
    [InlineData("M-02", 84.50)]
    [InlineData("M-03", 26.00)]
    [InlineData("M-01", 0.00)]
    [InlineData("T-05", 0.00)]
    [InlineData("M-04", 156.00)]
    public void MesasSinDesglose_MismoImporteSeleccionadoEnSalonesResumenYCaja(string codigo, double esperadoD)
    {
        var esperado = (decimal)esperadoD;
        foreach (var mesa in codigo == "M-04" ? new[] { Mesa(codigo) } : SalonesMesasSimulacion.CrearMesasDemo().Where(m => !m.TienePedidosIndividuales && m.EtiquetaMesa == codigo))
        {
            var sel = new SeleccionCobroSimulada(mesa.PedidosEfectivos);
            var resumen = SalonesMesasSimulacion.CalcularResumen(mesa, sel);
            var barra = SalonesMesasSimulacion.CrearResumenBarraSeleccion(mesa, sel)!;
            var cuenta = SalonesMesasSimulacion.CrearCuentaCaja(mesa, sel);
            Assert.Equal(esperado, resumen.ImporteSeleccionado);
            Assert.Equal(esperado, barra.ImporteSeleccionado);
            Assert.Equal(esperado, cuenta.ImporteSeleccionado);
        }
    }

    [Fact]
    public void TodasLasMesas_ImporteSeleccionadoCoincideEntrePanelResumenYCaja()
    {
        foreach (var mesa in SalonesMesasSimulacion.CrearMesasDemo())
        {
            var sel = new SeleccionCobroSimulada(mesa.PedidosEfectivos);
            var panel = SalonesMesasSimulacion.CalcularResumen(mesa, sel).ImporteSeleccionado;
            Assert.Equal(panel, SalonesMesasSimulacion.CrearResumenBarraSeleccion(mesa, sel)!.ImporteSeleccionado);
            Assert.Equal(panel, SalonesMesasSimulacion.CrearCuentaCaja(mesa, sel).ImporteSeleccionado);
            if (!mesa.TienePedidosIndividuales)
                Assert.Equal(mesa.SaldoPendienteEfectivo, panel);
        }
        Assert.True(SalonesMesasSimulacion.CrearCuentaCaja(Mesa("M-02"), null).EsCuentaCompletaSinDesglose);
        Assert.False(SalonesMesasSimulacion.CrearCuentaCaja(Mesa("T-05"), null).EsCuentaCompletaSinDesglose);
    }

    // ---------- Bloque 1: ajuste responsivo ----------

    public static TheoryData<double, double> Areas => new()
    {
        { 1280, 680 },
        { 1366, 728 },
        { 1920, 1040 },
        { 1024, 544 },  // 1280x720 al 125 % aprox.
        { 910, 485 },   // aprox. 1366x768 al 150 %
        { 853, 480 },
    };

    [Theory]
    [MemberData(nameof(Areas))]
    public void AjusteVentana_NuncaSuperaAreaNiAbreFueraDePantalla(double areaAncho, double areaAlto)
    {
        // Ventanas del POS: (ancho, alto, minAncho, minAlto)
        (double, double, double, double)[] ventanas =
        [
            (1366, 820, 900, 560),  // MainWindow
            (1240, 720, 960, 600),  // MesasWindow
            (1920, 1080, 960, 600), // --demo-mesas --tamano 1920x1080
            (760, 720, 620, 540),   // Caja
            (740, 560, 620, 480),   // Inventario
            (990, 660, 760, 560),   // Anulaciones
            (780, 720, 620, 580),   // Usuarios
            (710, 440, 550, 380),   // Respaldo
            (980, 640, 820, 520),   // Boceto caja
            (980, 640, 560, 420),   // Boceto catálogo
        ];

        foreach (var izquierda in new[] { 0.0, -1920.0, 100.0 })
        {
            foreach (var (w, h, mw, mh) in ventanas)
            {
                var r = AjusteVentanaResponsiva.Calcular(w, h, mw, mh, izquierda, 0, areaAncho, areaAlto);
                Assert.True(r.Ancho <= areaAncho, $"{w}x{h} ancho {r.Ancho} > {areaAncho}");
                Assert.True(r.Alto <= areaAlto, $"{w}x{h} alto {r.Alto} > {areaAlto}");
                Assert.True(r.AnchoMinimo <= r.Ancho);
                Assert.True(r.AltoMinimo <= r.Alto);
                Assert.True(r.AnchoMinimo >= 0 && r.AltoMinimo >= 0);
                Assert.True(r.Izquierda >= izquierda);
                Assert.True(r.Arriba >= 0);
                Assert.True(r.Izquierda + r.Ancho <= izquierda + areaAncho + 1e-9);
                Assert.True(r.Arriba + r.Alto <= areaAlto + 1e-9);
                // Si cabe, conserva el tamaño deseado.
                if (w <= areaAncho) Assert.Equal(w, r.Ancho);
                if (h <= areaAlto) Assert.Equal(h, r.Alto);
            }
        }
    }

    [Fact]
    public void AjusteVentana_ValoresInvalidos_NoProducenTamanosInvalidos()
    {
        var r = AjusteVentanaResponsiva.Calcular(double.NaN, -5, double.NaN, -1, double.NaN, double.PositiveInfinity, 1280, 680);
        Assert.Equal(1280, r.Ancho);
        Assert.Equal(680, r.Alto);
        Assert.Equal(0, r.Izquierda);
        Assert.Equal(0, r.Arriba);
        Assert.True(r.AnchoMinimo <= r.Ancho && r.AltoMinimo <= r.Alto);
    }

    [Theory]
    [InlineData(1280, 384)]
    [InlineData(1000, 300)]
    [InlineData(1920, 420)]
    [InlineData(500, 250)]
    public void PanelLateral_AnchoProporcionalYAcotado(double ancho, double esperado)
    {
        Assert.Equal(esperado, AjusteVentanaResponsiva.CalcularAnchoPanelLateral(ancho, 0.30, 300, 420), 3);
    }

    [Fact]
    public void Ventanas_UsanResizeModeCanResizeYHelperResponsivo()
    {
        var raiz = Raiz();
        if (raiz is null) return;
        foreach (var rel in new[]
        {
            "MainWindow.xaml", "MesasWindow.xaml", "CajaAperturaWindow.xaml", "InventoryWindow.xaml",
            "AnulacionesWindow.xaml", "UsuariosWindow.xaml", "RespaldoWindow.xaml",
            "bocetos/CajaBocetoWindow.xaml", "bocetos/CatalogoBocetoWindow.xaml"
        })
        {
            var xaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", rel));
            Assert.Contains("ResizeMode=\"CanResize\"", xaml);
            Assert.DoesNotContain("CanMinimize", xaml);
        }
        foreach (var rel in new[]
        {
            "MainWindow.xaml.cs", "MesasWindow.xaml.cs", "CajaAperturaWindow.xaml.cs", "InventoryWindow.xaml.cs",
            "AnulacionesWindow.xaml.cs", "UsuariosWindow.xaml.cs", "RespaldoWindow.xaml.cs",
            "bocetos/CajaBocetoWindow.xaml.cs", "bocetos/CatalogoBocetoWindow.xaml.cs"
        })
        {
            var cs = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", rel));
            Assert.Contains("VentanaResponsivaHelper.AplicarAjusteResponsivo", cs);
        }
        var main = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MainWindow.xaml"));
        Assert.DoesNotContain("ResizeMode=\"CanMinimize\"", main);
        Assert.Contains("<WrapPanel Orientation=\"Horizontal\" VerticalAlignment=\"Top\"/>", main);
    }

    /// <summary>Réplica del formato de presentación (no se compila presentación en las pruebas).</summary>
    private static string TextoBarra(ResumenBarraSeleccion r) =>
        $"Seleccionado para cobrar: {Moneda(r.ImporteSeleccionado)}";

    private static string? Raiz()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "POS-CAFETERIA-G.slnx")))
            dir = dir.Parent;
        return dir?.FullName;
    }
}
