using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CafeDeMamaOliPOS.Modelos;
using Xunit;

namespace PosCafeteria.Tests;

public sealed class RevisionPr33Fase1Tests
{
    private static string ObtenerRaizRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "POS-CAFETERIA-G.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("No se encontró la raíz del repositorio (POS-CAFETERIA-G.slnx).");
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

        Assert.Contains("Simulación", m04.ResumenSeleccionSimulacion);
        Assert.Contains("S/ 202.00", m04.ResumenSeleccionSimulacion);
        Assert.Contains("S/ 46.00", m04.ResumenSeleccionSimulacion);
        Assert.Contains("S/ 156.00", m04.ResumenSeleccionSimulacion);
    }

    [Fact]
    public void Mesas_PermitenEstadosCombinadosDeOcupacionQrPreparacionYPago()
    {
        var mesas = SalonesMesasSimulacion.CrearMesasDemo();
        var m04 = Assert.Single(mesas, m => m.EtiquetaMesa == "M-04");
        Assert.Equal("Ocupada", m04.Estado);
        Assert.True(m04.EsQrActivo);
        Assert.Equal("QR: Activo", m04.EtiquetaQr);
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
            Assert.Equal("QR: Activo", m.EtiquetaQr);
            Assert.DoesNotContain("Por confirmar", m.EtiquetaQr, StringComparison.OrdinalIgnoreCase);
        });

        Assert.DoesNotContain(qrActivos, m => m.EtiquetaMesa == "M-03");
        Assert.DoesNotContain(qrActivos, m => m.EtiquetaMesa == "VIP-2");

        var qrPorConfirmar = SalonesMesasSimulacion.FiltrarMesas(mesas, "Todos", "QR por confirmar");
        Assert.Contains(qrPorConfirmar, m => m.EtiquetaMesa == "M-03");
        Assert.Contains(qrPorConfirmar, m => m.EtiquetaMesa == "VIP-2");
        Assert.All(qrPorConfirmar, m => Assert.Equal("QR: Por confirmar", m.EtiquetaQr));
    }

    [Fact]
    public void ColoresOcupada_CoincidenEntreLeyendaYTarjetasSinUsarRojo()
    {
        var coloresOcupada = SalonesMesasSimulacion.ObtenerColoresOcupacion("Ocupada");
        Assert.Equal("#1E293B", coloresOcupada.BordeHex);
        Assert.Equal("#1E293B", coloresOcupada.TextoHex);
        Assert.DoesNotContain("8B1E1E", coloresOcupada.BordeHex, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FEE2E2", coloresOcupada.FondoHex, StringComparison.OrdinalIgnoreCase);

        var mesasXaml = File.ReadAllText(Path.Combine(ObtenerRaizRepo(), "src", "presentacion", "MesasWindow.xaml"));
        Assert.Contains(@"Text=""■ Ocupada"" Foreground=""#1E293B""", mesasXaml);
        Assert.Contains(@"Text=""■ Disponible"" Foreground=""#15803D""", mesasXaml);
        Assert.Contains(@"Text=""■ Reservada"" Foreground=""#1D4ED8""", mesasXaml);
        Assert.Contains(@"Text=""■ Fuera de servicio"" Foreground=""#475569""", mesasXaml);
    }

    [Fact]
    public void BotonPrincipal_DiferenciaReposoHoverYDeshabilitado()
    {
        var raiz = ObtenerRaizRepo();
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
        var raiz = ObtenerRaizRepo();
        var mainXaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MainWindow.xaml"));
        var mainCs = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MainWindow.xaml.cs"));

        // Error de inicio de sesión y error de validación en rojo
        Assert.Contains(@"x:Name=""BorderLoginError"" Background=""#FEF2F2"" BorderBrush=""#FCA5A5""", mainXaml);
        Assert.Contains(@"x:Name=""TxtLoginError"" Text=""Usuario o contraseña incorrectos"" Foreground=""#B91C1C""", mainXaml);
        Assert.Contains(@"x:Name=""BorderValidationError"" Background=""#FEF2F2"" BorderBrush=""#FCA5A5""", mainXaml);
        Assert.Contains(@"x:Name=""TxtValidationError"" Text=""Error de validación"" Foreground=""#B91C1C""", mainXaml);

        // Acción destructiva de quitar producto en rojo
        Assert.Contains(@"Click=""RemoveItem_Click""", mainXaml);
        Assert.Contains(@"Foreground=""#DC2626"" FontSize=""13"" Cursor=""Hand"" ToolTip=""Quitar producto""", mainXaml);

        // Sin anuncios falsos ni textos técnicos para el cajero
        Assert.DoesNotContain("QR listo", mainXaml);
        Assert.DoesNotContain("Ingrese un usuario registrado en SQLite", mainXaml);
        Assert.DoesNotContain("CAFETERÍA DE MAMÁ OLI", mainCs);

        // Ventanas secundarias sin marca heredada ni fondo rosado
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
        var raiz = ObtenerRaizRepo();
        var mesasXaml = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "MesasWindow.xaml"));
        var appCs = File.ReadAllText(Path.Combine(raiz, "src", "presentacion", "App.xaml.cs"));
        var docMulti = File.ReadAllText(Path.Combine(raiz, "docs", "arquitectura", "multiples-comensales-cobro-fase-1.md"));

        // Accesos directos en UI y CLI para demostración
        Assert.Contains("BtnAbrirBocetoCaja_Click", mesasXaml);
        Assert.Contains("BtnAbrirBocetoCatalogo_Click", mesasXaml);
        Assert.Contains("--demo-mesas", appCs);
        Assert.Contains("--demo-boceto-caja", appCs);
        Assert.Contains("--demo-boceto-catalogo", appCs);

        // Mesa 5 en documentación ya no muestra [x] en pedido pagado
        Assert.DoesNotContain("[x] #PED-101", docMulti);

        // XAML bien formado en las ventanas modificadas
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
