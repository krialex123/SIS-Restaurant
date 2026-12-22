using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using PosCafeteria.Dominio;
using Xunit;

namespace PosCafeteria.Tests;

public sealed class RevisionPr33Fase1Tests
{
    private static string? IntentarObtenerRaizConPresentacion()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "presentacion")) &&
                File.Exists(Path.Combine(dir.FullName, "src", "presentacion", "MesasWindow.xaml")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return null;
    }

    [Fact]
    public void MesaM04_MuestraCincoPedidosDeCuatroComensalesYTotalesExactos()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        var m04 = Assert.Single(mesas, m => m.EtiquetaMesa == "M-04");

        Assert.Equal(5, m04.PedidosEfectivos.Count);
        Assert.Equal(4, m04.CantidadComensales);
        Assert.Equal(2, m04.PedidosEfectivos.Count(p => p.Comensal.Contains("Ana", StringComparison.OrdinalIgnoreCase)));

        Assert.Equal(202.00m, m04.TotalConsumoEfectivo);
        Assert.Equal(46.00m, m04.TotalPagadoEfectivo);
        Assert.Equal(156.00m, m04.SaldoPendienteEfectivo);

        var p101 = Assert.Single(m04.PedidosEfectivos, p => p.Codigo == "P-101");
        Assert.True(p101.PagadoCompleto);
        Assert.Equal(32.00m, p101.Total);
        Assert.Equal(32.00m, p101.Pagado);
        Assert.Equal(0.00m, p101.Saldo);
        Assert.False(p101.SeleccionableParaCobro);

        var p103 = Assert.Single(m04.PedidosEfectivos, p => p.Codigo == "P-103");
        Assert.False(p103.PagadoCompleto);
        Assert.Equal(28.00m, p103.Total);
        Assert.Equal(14.00m, p103.Pagado);
        Assert.Equal(14.00m, p103.Saldo);
        Assert.True(p103.SeleccionableParaCobro);

        // El resumen de presentación se arma en DetalleMesaViewModel (src/presentacion).
        var resumen = SalonesMesasSimulacion.CalcularResumen(m04, new SeleccionCobroSimulada(m04.PedidosEfectivos));
        Assert.Equal(202.00m, resumen.ConsumoTotal);
        Assert.Equal(46.00m, resumen.Pagado);
        Assert.Equal(156.00m, resumen.SaldoPendiente);
    }

    [Fact]
    public void Mesas_PermitenEstadosCombinadosDeOcupacionQrPreparacionYPago()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        var m04 = Assert.Single(mesas, m => m.EtiquetaMesa == "M-04");
        Assert.Equal("Ocupada", m04.Estado);
        Assert.True(m04.EsQrActivo);
        Assert.Equal("Activo", m04.EstadoQr);
        Assert.Equal("En preparación", m04.EstadoPreparacion);
        Assert.Equal("Pago parcial", m04.EstadoPago);

        var m02 = Assert.Single(mesas, m => m.EtiquetaMesa == "M-02");
        Assert.Equal("Ocupada", m02.Estado);
        Assert.True(m02.EsQrActivo);
        Assert.Equal("En preparación", m02.EstadoPreparacion);
        Assert.Equal("Pend. cobro", m02.EstadoPago);
    }

    [Fact]
    public void FiltroQrActivo_CoincideConTarjetasYExcluyeQrPorConfirmar()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        var qrActivos = SalonesMesasSimulacion.FiltrarMesas(mesas, "Todos", "QR activo");

        Assert.NotEmpty(qrActivos);
        Assert.All(qrActivos, m =>
        {
            Assert.True(m.EsQrActivo);
            Assert.Equal("Activo", m.EstadoQr);
            Assert.DoesNotContain("Por confirmar", m.EstadoQr, StringComparison.OrdinalIgnoreCase);
        });

        Assert.DoesNotContain(qrActivos, m => m.EtiquetaMesa == "M-03");
        Assert.DoesNotContain(qrActivos, m => m.EtiquetaMesa == "VIP-2");

        var qrPorConfirmar = SalonesMesasSimulacion.FiltrarMesas(mesas, "Todos", "QR por confirmar");
        Assert.Contains(qrPorConfirmar, m => m.EtiquetaMesa == "M-03");
        Assert.Contains(qrPorConfirmar, m => m.EtiquetaMesa == "VIP-2");
        Assert.All(qrPorConfirmar, m => Assert.Equal("Por confirmar", m.EstadoQr));
    }

    [Fact]
    public void ColoresOcupada_CoincidenEntreLeyendaYTarjetasSinUsarRojo()
    {
        // Los colores viven en presentación; se verifican en el código fuente y el XAML.
        var raizColores = IntentarObtenerRaizConPresentacion();
        if (raizColores is not null)
        {
            var paleta = File.ReadAllText(Path.Combine(raizColores, "src", "presentacion", "Modelos", "SalonesMesasPresentacion.cs"));
            Assert.Contains(@"EstadoOcupacionMesa.Ocupada => new(""#1E293B"", ""#E2E8F0"", ""#1E293B"")", paleta);
            Assert.DoesNotContain("8B1E1E", paleta, StringComparison.OrdinalIgnoreCase);
        }

        var raiz = IntentarObtenerRaizConPresentacion();
        if (raiz is null) return;

        var mesasXaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MesasWindow.xaml"));
        Assert.Contains(@"Text=""■ Ocupada"" Foreground=""#1E293B""", mesasXaml);
        Assert.Contains(@"Text=""■ Disponible"" Foreground=""#15803D""", mesasXaml);
        Assert.Contains(@"Text=""■ Reservada"" Foreground=""#1D4ED8""", mesasXaml);
        Assert.Contains(@"Text=""■ Fuera de servicio"" Foreground=""#475569""", mesasXaml);
    }

    [Fact]
    public void BotonPrincipal_DiferenciaReposoHoverYDeshabilitado()
    {
        var raiz = IntentarObtenerRaizConPresentacion();
        if (raiz is null) return;

        var estilos = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "EstilosVentanas.xaml"));
        var mainXaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MainWindow.xaml"));

        Assert.Contains(@"x:Key=""BrandPrimaryBrush"" Color=""#0F766E""", estilos);
        Assert.Contains(@"x:Key=""BrandPrimaryHoverBrush"" Color=""#115E59""", estilos);
        Assert.Contains(@"Property=""IsEnabled"" Value=""False""", estilos);

        Assert.Contains(@"x:Key=""PrimaryRed"" Color=""#0F766E""", mainXaml);
        Assert.Contains(@"x:Key=""DarkRed"" Color=""#115E59""", mainXaml);
        Assert.Contains(@"Property=""IsEnabled"" Value=""False""", mainXaml);
    }

    [Fact]
    public void ErroresYAccionesDestructivas_UsanRojoYTextosTecnicosSeEliminanDeLaUi()
    {
        var raiz = IntentarObtenerRaizConPresentacion();
        if (raiz is null) return;

        var mainXaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MainWindow.xaml"));
        var mainCs = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MainWindow.xaml.cs"));

        Assert.Contains(@"x:Name=""BorderLoginError"" Background=""#FEF2F2"" BorderBrush=""#FCA5A5""", mainXaml);
        Assert.Contains(@"x:Name=""TxtLoginError"" Text=""Usuario o contraseña incorrectos"" Foreground=""#B91C1C""", mainXaml);
        Assert.Contains(@"x:Name=""BorderValidationError"" Background=""#FEF2F2"" BorderBrush=""#FCA5A5""", mainXaml);
        Assert.Contains(@"x:Name=""TxtValidationError"" Text=""Error de validación"" Foreground=""#B91C1C""", mainXaml);

        Assert.Contains(@"Click=""RemoveItem_Click""", mainXaml);
        Assert.Contains(@"Foreground=""#DC2626"" FontSize=""13"" Cursor=""Hand"" ToolTip=""Quitar producto""", mainXaml);

        Assert.DoesNotContain("QR listo", mainXaml);
        Assert.DoesNotContain("Ingrese un usuario registrado en SQLite", mainXaml);
        Assert.DoesNotContain("CAFETERÍA DE MAMÁ OLI", mainCs);

        foreach (var archivo in new[] { "AnulacionesWindow.xaml", "CajaAperturaWindow.xaml", "InventoryWindow.xaml", "RespaldoWindow.xaml", "UsuariosWindow.xaml" })
        {
            var contenido = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", archivo));
            Assert.DoesNotContain("Café de Mamá Oli", contenido);
            Assert.DoesNotContain("#FFF7F7", contenido);
        }
    }

    [Fact]
    public void BocetosTienenAccesoDemoYDocumentacionMesa5NoMarcaPagadoComoSeleccionado()
    {
        var raiz = IntentarObtenerRaizConPresentacion();
        if (raiz is null) return;

        var mesasXaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MesasWindow.xaml"));
        var appCs = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "App.xaml.cs"));
        var docMulti = File.ReadAllText(Path.Combine(raiz, "docs", "arquitectura", "multiples-comensales-cobro-fase-1.md"));

        Assert.Contains("BtnAbrirBocetoCaja_Click", mesasXaml);
        Assert.Contains("BtnAbrirBocetoCatalogo_Click", mesasXaml);
        Assert.Contains("--demo-mesas", appCs);
        Assert.Contains("--demo-boceto-caja", appCs);
        Assert.Contains("--demo-boceto-catalogo", appCs);

        Assert.DoesNotContain("[x] #PED-101", docMulti);

        foreach (var rel in new[]
        {
            "src/presentacion/EstilosVentanas.xaml",
            "src/presentacion/MainWindow.xaml",
            "src/presentacion/MesasWindow.xaml",
            "src/presentacion/bocetos/CajaBocetoWindow.xaml",
            "src/presentacion/bocetos/CatalogoBocetoWindow.xaml"
        })
        {
            var doc = XDocument.Load(Path.Combine(raiz, rel));
            Assert.NotNull(doc.Root);
        }
    }
}
