using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;
using Microsoft.Win32;
using System.Threading.Tasks;
using PosCafeteria.Dominio.Contratos;

namespace CafeDeMamaOliPOS;

public partial class MainWindow : Window
{
    // =====================================================
    // VARIABLES PRINCIPALES
    // =====================================================

    private List<Product> _allProducts = new List<Product>();

    private string _currentCategory = string.Empty;
    private readonly ISesionLocalServicio _servicioAutenticacion;
    private readonly IGestionCatalogoServicio _servicioCatalogo;
    private readonly IConsultaClienteServicio _servicioCliente;
    private readonly IAperturaCajaServicio _servicioCaja;
    private readonly ICobroLocalServicio _servicioCobro;
    private readonly IHistorialGerenciaServicio _servicioGerencia;
    private readonly IBorradoresLocalServicio _servicioBorradores;
    private readonly IAnulacionLocalServicio _servicioAnulacion;
    private readonly IUsuariosLocalServicio _servicioUsuarios;
    private readonly IRespaldoLocalServicio _servicioRespaldo;
    private List<CompletedSaleRecord> _ventasGerencia = new();
    private List<ShiftCloseRecord> _cierresGerencia = new();
    private bool _consultandoGerencia;
    private static DateTime HoyPeru => DateTime.UtcNow.AddHours(-5).Date;
    private bool _procesandoCobro;
    private readonly IRegistroCobroPendiente _registroCobro;
    private OperacionCobroPendiente? _operacionPendiente;
    private SaleSession? _sesionCobroPendiente;
    private bool _cobroIncierto => _operacionPendiente is not null;
    private bool _operacionCliente;
    private SesionUsuarioDto? _sesion;
    private bool _operacionCatalogo;
    private bool _procesandoLogin;
    private bool EsAdministrador => _sesion?.Rol == "Administrador";

    private ObservableCollection<SaleSession> _saleSessions =
        new ObservableCollection<SaleSession>();

    private SaleSession _activeSession = new SaleSession();

    private int _sessionCounter = 1;
    private bool _isCapsLockOn = false;

    // =====================================================
    // SERIES Y CORRELATIVOS
    // =====================================================

    private const string InternalType = "Venta Interna";

    private string _lastGeneratedSerieCorrelativo =
        "Comprobante";

    // =====================================================
    // FILTROS DE REPORTES
    // =====================================================

    private readonly Dictionary<DataGrid, Action> _filtrosReportes =
        new Dictionary<DataGrid, Action>();

    private readonly Dictionary<DataGrid, string> _periodosReportes =
        new Dictionary<DataGrid, string>();

    // =====================================================
    // CONSTRUCTOR PRINCIPAL
    // =====================================================

    public MainWindow(ISesionLocalServicio autenticacion, IGestionCatalogoServicio catalogo, IConsultaClienteServicio clientes, IAperturaCajaServicio caja, ICobroLocalServicio cobro, IHistorialGerenciaServicio gerencia, IBorradoresLocalServicio borradores, IAnulacionLocalServicio anulacion, IUsuariosLocalServicio usuarios, IRespaldoLocalServicio respaldo, IRegistroCobroPendiente registroCobro)
    {
        _servicioAutenticacion = autenticacion ?? throw new ArgumentNullException(nameof(autenticacion));
        _servicioCatalogo = catalogo ?? throw new ArgumentNullException(nameof(catalogo));
        _servicioCliente = clientes ?? throw new ArgumentNullException(nameof(clientes));
        _servicioCaja = caja ?? throw new ArgumentNullException(nameof(caja));
        _servicioCobro = cobro ?? throw new ArgumentNullException(nameof(cobro));
        _servicioGerencia = gerencia ?? throw new ArgumentNullException(nameof(gerencia));
        _servicioBorradores = borradores ?? throw new ArgumentNullException(nameof(borradores));
        _servicioAnulacion = anulacion ?? throw new ArgumentNullException(nameof(anulacion));
        _servicioUsuarios = usuarios ?? throw new ArgumentNullException(nameof(usuarios));
        _servicioRespaldo = respaldo ?? throw new ArgumentNullException(nameof(respaldo));
        _registroCobro = registroCobro ?? throw new ArgumentNullException(nameof(registroCobro));
        InitializeComponent();
        // Ventana principal adaptable: se ajusta al área de trabajo (barra de tareas y escalado) y permite maximizar/redimensionar.
        Utilidades.VentanaResponsivaHelper.AplicarAjusteResponsivo(this, Width, Height, MinWidth, MinHeight);
        Closing += (_, args) => { if (_procesandoCobro || _operacionCliente || !IsEnabled) args.Cancel = true; else if (_sesion != null && _saleSessions.Any(x => x.Items.Count > 0) && MessageBox.Show("Solo se recuperarán los pedidos guardados. ¿Salir?", "Pedidos", MessageBoxButton.YesNo) != MessageBoxResult.Yes) args.Cancel = true; };

        // Los servicios SQLite son la única fuente de persistencia comercial.
        InitializeFirstSession();
        FilterProducts();
        HighlightSelectedCategoryButton();

        TxtLoginUser.Focus();
    }

    // =====================================================
    // DISEÑO RESPONSIVO
    // =====================================================

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ColumnaDetalleVenta is null) return;
        try
        {
            // En anchos reducidos el detalle de venta usa una proporción algo mayor para mantener legibles importes y botones.
            var ancho = e.NewSize.Width > 0 ? e.NewSize.Width : ActualWidth;
            ColumnaDetalleVenta.Width = ancho < 1180
                ? new GridLength(1.25, GridUnitType.Star)
                : new GridLength(1.0, GridUnitType.Star);
        }
        catch (Exception)
        {
            // El ajuste visual nunca debe interrumpir la venta en curso.
        }
    }

    // =====================================================
    // COLORES DEL SISTEMA
    // =====================================================

    private static Brush CrearColor(string color)
    {
        return new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(color));
    }

    // =====================================================
    // PANTALLA DE INGRESO
    // =====================================================

    private void TxtLoginUser_GotFocus(
        object sender, RoutedEventArgs e)
    {
        BorderLoginError.Visibility = Visibility.Collapsed;
    }

    private void PwdLoginPassword_GotFocus(
        object sender, RoutedEventArgs e)
    {
        BorderLoginError.Visibility = Visibility.Collapsed;
        VirtualKeypadPanel.Visibility = Visibility.Visible;
    }

    private void PwdLoginPassword_MouseDown(
        object sender, MouseButtonEventArgs e)
    {
        BorderLoginError.Visibility = Visibility.Collapsed;
        VirtualKeypadPanel.Visibility = Visibility.Visible;
    }

    private void BtnHideKeypad_Click(
        object sender, RoutedEventArgs e)
    {
        VirtualKeypadPanel.Visibility = Visibility.Collapsed;
    }

    private void KeypadChar_Click(
        object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Content != null)
        {
            string ch = btn.Content.ToString() ?? string.Empty;

            PwdLoginPassword.Password +=
                _isCapsLockOn ? ch.ToUpper() : ch.ToLower();

            BorderLoginError.Visibility = Visibility.Collapsed;
        }
    }

    private void KeypadCaps_Click(
        object sender, RoutedEventArgs e)
    {
        _isCapsLockOn = !_isCapsLockOn;

        BtnCapsLock.Background = _isCapsLockOn
            ? CrearColor("#F0FDFA")
            : Brushes.White;

        BtnCapsLock.Foreground = _isCapsLockOn
            ? CrearColor("#0F766E")
            : CrearColor("#1F2937");
    }

    private void KeypadBackspace_Click(
        object sender, RoutedEventArgs e)
    {
        if (PwdLoginPassword.Password.Length > 0)
        {
            PwdLoginPassword.Password =
                PwdLoginPassword.Password.Substring(
                    0,
                    PwdLoginPassword.Password.Length - 1);
        }
    }

    private void KeypadClear_Click(
        object sender, RoutedEventArgs e)
    {
        PwdLoginPassword.Password = string.Empty;
    }

    private void LoginInput_KeyDown(
        object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            AttemptLogin();
    }

    private void BtnLoginSubmit_Click(
        object sender, RoutedEventArgs e)
    {
        AttemptLogin();
    }

    private async void AttemptLogin()
    {
        if (_procesandoLogin || _operacionCatalogo) return;
        _procesandoLogin = true;
        try
        {
            var resultado = await _servicioAutenticacion.IniciarSesionAsync(
                new CredencialesIngreso(TxtLoginUser.Text.Trim(), PwdLoginPassword.Password));
            if (!resultado.Exitoso || resultado.Valor == null)
            {
                TxtLoginError.Text = resultado.Error?.Mensaje ?? "No se pudo autenticar.";
                BorderLoginError.Visibility = Visibility.Visible;
                return;
            }
            _sesion = resultado.Valor;
            _operacionPendiente = _registroCobro.Leer();
            _sesionCobroPendiente = null;
            if (_operacionPendiente is not null && _operacionPendiente.UsuarioId != _sesion.UsuarioId && !EsAdministrador)
            {
                _servicioAutenticacion.CerrarSesion(_sesion.SesionId);
                _sesion = null;
                TxtLoginError.Text = "Hay un cobro pendiente de otro usuario. Ingrese como titular o administrador para recuperarlo.";
                BorderLoginError.Visibility = Visibility.Visible;
                return;
            }
            if (!await LoadCatalogAsync())
            {
                _servicioAutenticacion.CerrarSesion(_sesion.SesionId);
                _sesion = null;
                return;
            }
            if (!await RecuperarBorradoresAsync())
            {
                _servicioAutenticacion.CerrarSesion(_sesion.SesionId);
                _sesion = null;
                return;
            }
            string nombre = _sesion.NombreUsuario;
            TxtLoggedUserName.Text = nombre;
            TxtLoggedUserInitials.Text = nombre.Substring(0, Math.Min(2, nombre.Length)).ToUpperInvariant();
            BorderLoginError.Visibility = Visibility.Collapsed;
            VirtualKeypadPanel.Visibility = Visibility.Collapsed;
            LoginScreenOverlay.Visibility = Visibility.Collapsed;
            ActualizarPanelCobroPendiente();
        }
        catch (Exception ex)
        {
            if (_sesion != null) _servicioAutenticacion.CerrarSesion(_sesion.SesionId);
            _sesion = null;
            TxtLoginError.Text = "No se pudo iniciar sesión.";
            BorderLoginError.Visibility = Visibility.Visible;
            MessageBox.Show(ex.Message, "Inicio de sesión", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            PwdLoginPassword.Password = string.Empty;
            _procesandoLogin = false;
        }
    }

    private void BtnLogout_Click(
        object sender, RoutedEventArgs e)
    {
        if (_operacionCatalogo || _procesandoLogin || _operacionCliente || _procesandoCobro || _cobroIncierto) return;
        if (_saleSessions.Any(x => x.Items.Count > 0) && MessageBox.Show("Los cambios que no haya guardado en pedidos se perderán. ¿Cerrar sesión?", "Pedidos", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (_sesion != null) _servicioAutenticacion.CerrarSesion(_sesion.SesionId);
        _sesion = null;
        _allProducts.Clear();
        _saleSessions.Clear();
        InitializeFirstSession();
        FilterProducts();
        ModalAddProductOverlay.Visibility = Visibility.Collapsed;
        TxtLoginUser.Text = string.Empty;
        PwdLoginPassword.Password = string.Empty;

        VirtualKeypadPanel.Visibility = Visibility.Collapsed;
        BorderLoginError.Visibility = Visibility.Collapsed;
        LoginScreenOverlay.Visibility = Visibility.Visible;

        TxtLoginUser.Focus();
    }

    // =====================================================
    // CATÁLOGO DE PRODUCTOS
    // =====================================================

    private async Task<bool> LoadCatalogAsync()
    {
        if (_sesion == null) return false;
        try
        {
            var productos = await _servicioCatalogo.ConsultarCatalogoAsync(
                new FiltroCatalogoRequest(null, null, SoloActivos: !EsAdministrador));
            var categorias = await _servicioCatalogo.ListarCategoriasAsync();
            if (!productos.Exitoso || productos.Valor == null ||
                !categorias.Exitoso || categorias.Valor == null)
            {
                MessageBox.Show(productos.Error?.Mensaje ?? categorias.Error?.Mensaje ?? "No se pudo cargar el catálogo.");
                _allProducts.Clear();
                FilterProducts();
                return false;
            }
            _allProducts = productos.Valor.Select(p => new Product
            {
                Id = p.Id,
                Name = p.Nombre,
                Price = p.PrecioFinal,
                Category = p.CategoriaNombre,
                Icon = p.Icono ?? IconoCategoria(p.CategoriaNombre),
                Stock = p.Stock,
                IsActive = p.Activo
            }).ToList();
            ActualizarCategorias(categorias.Valor);
            HighlightSelectedCategoryButton();
            FilterProducts();
            return true;
        }
        catch (Exception ex)
        {
            _allProducts.Clear();
            FilterProducts();
            MessageBox.Show("Error al consultar el catálogo: " + ex.Message);
            return false;
        }
    }

    private static string IconoCategoria(string nombre) => nombre switch
    {
        "Cafés" => "☕",
        "Bebidas" => "🥤",
        "Parrillas" => "🍖",
        "Piqueos" => "🍟",
        "Postres" => "🍰",
        _ => "🍽"
    };

    private void ActualizarCategorias(IReadOnlyList<CategoriaCatalogoDto> categorias)
    {
        // Se conserva el estilo de tarjetas y se cargan los nombres reales.
        PanelCategoriasCatalogo.Children.Clear();
        var nombres = categorias.Select(c => c.Nombre).Concat(_allProducts.Select(p => p.Category))
            .Distinct(StringComparer.Ordinal).OrderBy(n => n).ToList();
        nombres.Insert(0, string.Empty);
        PanelCategoriasCatalogo.Columns = Math.Min(5, nombres.Count);
        foreach (string nombre in nombres)
        {
            var contenido = new StackPanel();
            contenido.Children.Add(new TextBlock
            {
                Text = nombre.Length == 0 ? "🍽" : IconoCategoria(nombre),
                FontSize = 24,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            contenido.Children.Add(new TextBlock
            {
                Text = nombre.Length == 0 ? "Todos" : nombre,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 4, 0, 0)
            });
            var boton = new Button
            {
                Tag = nombre,
                Content = contenido,
                Margin = new Thickness(4, 0, 4, 0),
                Style = (Style)FindResource("CategoryCardButtonStyle")
            };
            boton.Click += Category_Click;
            PanelCategoriasCatalogo.Children.Add(boton);
        }
        if (!nombres.Contains(_currentCategory)) _currentCategory = string.Empty;
        CmbNewProdCategory.Items.Clear();
        CmbNewProdCategory.Items.Add(new ComboBoxItem { Content = "Sin categoría" });
        foreach (var cat in categorias)
            CmbNewProdCategory.Items.Add(new ComboBoxItem { Content = cat.Nombre, Tag = cat.Id });
        CmbNewProdCategory.SelectedIndex = 0;
        CmbNewProdIcon.IsEnabled = false;
        CmbNewProdIcon.ToolTip = "El modelo actual no guarda iconos personalizados; se usa el icono de la categoría.";
    }

    private Customer CreateDefaultCustomer()
    {
        return new Customer
        {
            FullName = "Público General",
            Dni = "00000000",
            Phone = "-",
            Address = "Mostrador",
            Email = string.Empty
        };
    }

    // =====================================================
    // SESIONES Y MULTIVENTAS
    // =====================================================

    private void InitializeFirstSession()
    {
        var initialSession = new SaleSession
        {
            SessionId = _sessionCounter++,
            IgvPercent = 18m,
            IsTakeaway = false,
            ComprobanteType = "Boleta",
            Customer = CreateDefaultCustomer()
        };

        _saleSessions.Add(initialSession);

        SessionsListBox.ItemsSource = _saleSessions;
        TakeawaySessionsListBox.ItemsSource = _saleSessions;

        SwitchToSession(initialSession);
    }

    private void SwitchToSession(SaleSession? session)
    {
        if (session == null)
            return;

        _activeSession = session;

        CartListBox.ItemsSource = _activeSession.Items;

        TxtDiscount.Text =
            _activeSession.DiscountPercent.ToString(
                "0.##",
                CultureInfo.InvariantCulture);

        if (CmbIgvRate != null)
        {
            CmbIgvRate.SelectedIndex =
                _activeSession.IgvPercent == 10.5m ? 1 : 0;
        }

        UpdateSessionHeaderUI();
        RecalculateTotals();
    }

    private void UpdateSessionHeaderUI()
    {
        if (TxtActiveSessionBadge == null ||
            TxtCheckoutCustomerName == null)
            return;

        var cust = _activeSession.Customer;

        TxtActiveSessionBadge.Text =
            $"{_activeSession.SessionTitle} • {cust.FullName}" + (_activeSession.BorradorId is int id ? $" [Pedido #{id}]" : "");

        if (_activeSession.IsTakeaway)
        {
            BadgeOrderType.Background = CrearColor("#B45309");
            TxtOrderTypeTag.Text = "🛵 PARA LLEVAR";
        }
        else
        {
            BadgeOrderType.Background = CrearColor("#1E293B");
            TxtOrderTypeTag.Text = "🍽️ EN LOCAL";
        }

        TxtCheckoutCustomerName.Text =
            $"👤 {cust.FullName}";

        TxtCheckoutCustomerDni.Text =
            $"DNI: {cust.Dni}";

        TxtCheckoutCustomerDetails.Text =
            $"📍 {cust.Address} • 📞 {cust.Phone}";

        if (!string.IsNullOrWhiteSpace(cust.Email))
        {
            TxtCheckoutCustomerEmail.Text =
                $"✉️ {cust.Email}";

            TxtCheckoutCustomerEmail.Visibility =
                Visibility.Visible;
        }
        else
        {
            TxtCheckoutCustomerEmail.Text = string.Empty;

            TxtCheckoutCustomerEmail.Visibility =
                Visibility.Collapsed;
        }

        TxtCheckoutDocType.Text = "Comprobante interno (INT-001) - sin validez tributaria";

        var template = BtnCliente?.Template;

        if (template != null &&
            template.FindName("TxtSalesCount", BtnCliente)
                is TextBlock countText)
        {
            countText.Text = _saleSessions.Count.ToString();
        }
    }

    // =====================================================
    // CATEGORÍAS Y BÚSQUEDA
    // =====================================================

    private void HighlightSelectedCategoryButton()
    {
        if (TxtCategoryBanner != null)
        {
            TxtCategoryBanner.Text =
                $"✨ Carta: {(string.IsNullOrEmpty(_currentCategory) ? "Todos" : _currentCategory)}";
        }

        if (PanelCategoriasCatalogo == null) return;
        var categoryButtons = PanelCategoriasCatalogo.Children.OfType<Button>();

        foreach (var btn in categoryButtons)
        {
            if (btn == null)
                continue;

            bool isSelected =
                btn.Tag?.ToString() == _currentCategory;

            btn.Background = isSelected
                ? CrearColor("#F0FDFA")
                : Brushes.White;

            btn.BorderBrush = isSelected
                ? CrearColor("#0F766E")
                : CrearColor("#CBD5E1");

            btn.BorderThickness = isSelected
                ? new Thickness(2.5)
                : new Thickness(1.5);

            btn.Foreground = isSelected
                ? CrearColor("#0F766E")
                : CrearColor("#334155");
        }
    }

    private void FilterProducts()
    {
        if (ProductsItemsControl == null)
            return;

        string search =
            TxtSearch?.Text?.Trim().ToLower()
            ?? string.Empty;

        var filtered = _allProducts.Where(p =>
            (string.IsNullOrEmpty(search) &&
             (string.IsNullOrEmpty(_currentCategory) || p.Category == _currentCategory)) ||
            (!string.IsNullOrEmpty(search) &&
             p.Name.ToLower().Contains(search)))
            .ToList();

        ProductsItemsControl.ItemsSource = filtered;
    }

    private void Category_Click(
        object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag != null)
        {
            _currentCategory =
                btn.Tag.ToString() ?? "Cafés";

            TxtSearch.Text = string.Empty;

            HighlightSelectedCategoryButton();
            FilterProducts();
        }
    }

    private void TxtSearch_TextChanged(
        object sender, TextChangedEventArgs e)
    {
        FilterProducts();
    }

    // =====================================================
    // TARJETAS DE PRODUCTOS
    // =====================================================

    private void ProductCard_MouseDown(
        object sender, MouseButtonEventArgs e)
    {
        if (sender is Border card)
        {
            card.RenderTransform =
                new ScaleTransform(0.95, 0.95);
        }
    }

    private void ProductCard_Click(
        object sender, MouseButtonEventArgs e)
    {
        if (sender is Border card)
        {
            card.RenderTransform =
                new ScaleTransform(1.05, 1.05);
        }

        if (sender is FrameworkElement element &&
            element.DataContext is Product product)
        {
            if (!product.IsActive)
            {
                MessageBox.Show(
                    $"El producto '{product.Name}' está INACTIVO.",
                    "Producto Inactivo",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            var existing = _activeSession.Items
                .FirstOrDefault(i => i.ProductId == product.Id);

            if ((existing?.Quantity ?? 0) >= product.Stock)
            {
                MessageBox.Show("No hay existencias suficientes para este producto.");
                return;
            }

            if (existing != null)
            {
                existing.Quantity++;
            }
            else
            {
                _activeSession.Items.Add(new CartItem
                {
                    ProductId = product.Id,
                    Name = product.Name,
                    UnitPrice = product.Price,
                    Quantity = 1
                });
            }

            RecalculateTotals();

            SessionsListBox.Items.Refresh();
            TakeawaySessionsListBox.Items.Refresh();
        }
    }

    // =====================================================
    // GESTIÓN DE PRODUCTOS
    // =====================================================

    private async void BtnOpenInventory_Click(object sender, RoutedEventArgs e)
    {
        if (!EsAdministrador || _sesion == null || _operacionCatalogo || _procesandoLogin) return;
        if (_servicioCatalogo is not IInventarioServicio inventario)
        {
            MessageBox.Show("Servicio de inventario no disponible.");
            return;
        }
        _operacionCatalogo = true;
        try
        {
            new InventoryWindow(_servicioCatalogo, inventario, _sesion) { Owner = this }.ShowDialog();
            await LoadCatalogAsync();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Inventario"); }
        finally { _operacionCatalogo = false; }
    }

    private void BtnOpenAddProductModal_Click(
        object sender, RoutedEventArgs e)
    {
        if (!EsAdministrador || _operacionCatalogo)
        {
            MessageBox.Show("Se requiere una sesión de administrador para gestionar productos.");
            return;
        }
        TxtNewProdName.Text = string.Empty;
        TxtNewProdPrice.Text = string.Empty;

        CmbNewProdCategory.SelectedIndex = 0;
        CmbNewProdIcon.SelectedIndex = 0;

        RbProdActivo.IsChecked = true;

        ModalAddProductOverlay.Visibility =
            Visibility.Visible;

        TxtNewProdName.Focus();
    }

    private void BtnCloseAddProductModal_Click(
        object sender, RoutedEventArgs e)
    {
        ModalAddProductOverlay.Visibility =
            Visibility.Collapsed;
    }

    private async void BtnSaveNewProduct_Click(object sender, RoutedEventArgs e)
    {
        if (_operacionCatalogo || _sesion == null || !EsAdministrador) return;
        if (!decimal.TryParse(TxtNewProdPrice.Text.Replace(",", "."), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out decimal precio))
        {
            MessageBox.Show("Ingrese un precio válido.");
            return;
        }
        int? categoriaId = (CmbNewProdCategory.SelectedItem as ComboBoxItem)?.Tag is int id ? id : null;
        _operacionCatalogo = true;
        try
        {
            var resultado = await _servicioCatalogo.GuardarProductoAsync(new GuardarProductoCatalogoRequest(
                null, TxtNewProdName.Text.Trim(), precio, categoriaId, RbProdActivo.IsChecked == true,
                _sesion.UsuarioId, _sesion.SesionId));
            if (!resultado.Exitoso)
            {
                MessageBox.Show(resultado.Error?.Mensaje ?? "No se pudo registrar el producto.");
                return;
            }
            ModalAddProductOverlay.Visibility = Visibility.Collapsed;
            _currentCategory = string.Empty;
            if (!await LoadCatalogAsync())
                MessageBox.Show("El producto se guardó. Vuelva a iniciar sesión para actualizar el catálogo.");
        }
        catch (Exception ex) { MessageBox.Show("No se pudo completar la operación: " + ex.Message); }
        finally { _operacionCatalogo = false; }
    }

    private async void BtnToggleProductStatus_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is Product producto)
            await CambiarEstadoCatalogoAsync(producto, !producto.IsActive);
    }

    private async void BtnDeleteCatalogProduct_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!EsAdministrador || _operacionCatalogo) return;
        if (sender is Button btn && btn.Tag is Product producto && producto.IsActive &&
            MessageBox.Show($"¿Desactivar '{producto.Name}'? Se conservará su historial.",
                "Desactivar producto", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await CambiarEstadoCatalogoAsync(producto, false);
    }

    private async Task CambiarEstadoCatalogoAsync(Product producto, bool activo)
    {
        if (_operacionCatalogo || _sesion == null || !EsAdministrador)
        {
            MessageBox.Show("Se requiere una sesión de administrador para gestionar productos.");
            return;
        }
        _operacionCatalogo = true;
        try
        {
            var resultado = await _servicioCatalogo.CambiarEstadoProductoAsync(
                new EstadoProductoCatalogoRequest(producto.Id, activo, _sesion.UsuarioId, _sesion.SesionId));
            if (!resultado.Exitoso)
            {
                MessageBox.Show(resultado.Error?.Mensaje ?? "No se pudo modificar el estado.");
                return;
            }
            if (!await LoadCatalogAsync())
                MessageBox.Show("El estado se guardó. Vuelva a iniciar sesión para actualizar el catálogo.");
        }
        catch (Exception ex) { MessageBox.Show("No se pudo completar la operación: " + ex.Message); }
        finally { _operacionCatalogo = false; }
    }

    // =====================================================
    // CONTROLES DEL CARRITO
    // =====================================================

    private void IncreaseQty_Click(
        object sender, RoutedEventArgs e)
    {
        if (sender is Button btn &&
            btn.Tag is CartItem item)
        {
            var producto = _allProducts.FirstOrDefault(p => p.Id == item.ProductId);
            if (producto == null || !producto.IsActive || item.Quantity >= producto.Stock)
            {
                MessageBox.Show("No hay existencias suficientes para este producto.");
                return;
            }
            item.Quantity++;

            RecalculateTotals();
            SessionsListBox.Items.Refresh();
        }
    }

    private void DecreaseQty_Click(
        object sender, RoutedEventArgs e)
    {
        if (sender is Button btn &&
            btn.Tag is CartItem item)
        {
            if (item.Quantity > 1)
                item.Quantity--;
            else
                _activeSession.Items.Remove(item);

            RecalculateTotals();
            SessionsListBox.Items.Refresh();
        }
    }

    private void RemoveItem_Click(
        object sender, RoutedEventArgs e)
    {
        if (sender is Button btn &&
            btn.Tag is CartItem item)
        {
            _activeSession.Items.Remove(item);

            RecalculateTotals();
            SessionsListBox.Items.Refresh();
        }
    }

    private void TxtDiscount_TextChanged(
        object sender, TextChangedEventArgs e)
    {
        if (_activeSession == null)
            return;

        if (decimal.TryParse(
            TxtDiscount.Text,
            NumberStyles.Any,
            CultureInfo.InvariantCulture,
            out decimal disc) &&
            disc >= 0 && disc <= 100)
        {
            _activeSession.DiscountPercent = disc;
        }
        else
        {
            _activeSession.DiscountPercent = 0;
        }

        RecalculateTotals();
    }

    private void CmbIgvRate_SelectionChanged(
        object sender, SelectionChangedEventArgs e)
    {
        if (_activeSession == null ||
            CmbIgvRate?.SelectedItem
                is not ComboBoxItem selectedItem)
            return;

        if (decimal.TryParse(
            selectedItem.Tag?.ToString(),
            NumberStyles.Any,
            CultureInfo.InvariantCulture,
            out decimal igvRate))
        {
            _activeSession.IgvPercent = igvRate;

            RecalculateTotals();
            SessionsListBox?.Items.Refresh();
        }
    }

    // =====================================================
    // CORRECCIÓN: PRECIOS FINALES, DESCUENTOS E IGV INCLUIDO
    // =====================================================

    private static decimal Moneda(decimal importe)
    {
        return Math.Round(
            importe,
            2,
            MidpointRounding.AwayFromZero);
    }

    private void RecalculateTotals()
    {
        if (_activeSession == null ||
            TxtSubTotal == null ||
            TxtTax == null ||
            TxtTotal == null ||
            BtnPay == null)
        {
            return;
        }

        var venta = _activeSession;

        // Los precios del catálogo ya incluyen IGV.

        venta.GrossAmount = Moneda(
            venta.Items.Sum(i => i.LineTotal));

        // Calcular el importe del descuento.

        venta.DiscountAmount = Moneda(
            venta.GrossAmount *
            venta.DiscountPercent / 100m);

        // Total final sin volver a sumar el impuesto.

        venta.CachedTotal =
            venta.GrossAmount -
            venta.DiscountAmount;

        // Desglosar la base imponible.

        venta.TaxableBase = Moneda(
            venta.CachedTotal /
            (1m + venta.IgvPercent / 100m));

        // Obtener el IGV incluido.

        venta.TaxAmount =
            venta.CachedTotal -
            venta.TaxableBase;

        // Actualizar la interfaz.

        TxtSubTotal.Text =
            $"S/ {venta.TaxableBase:F2}";

        TxtTax.Text =
            $"S/ {venta.TaxAmount:F2}";

        TxtTotal.Text =
            $"S/ {venta.CachedTotal:F2}";

        BtnPay.Content =
            $"Cobrar (S/ {venta.CachedTotal:F2})";
    }

    // =====================================================
    // GESTIÓN DE CLIENTES
    // =====================================================

    private void BtnAbrirPrototipoMesas_Click(object sender, RoutedEventArgs e)
    {
        var ventana = new MesasWindow { Owner = this };
        ventana.ShowDialog();
    }

    private void BtnCliente_Click(
        object sender, RoutedEventArgs e)
    {
        OpenClienteModal();
    }

    private void CheckoutCustomerCard_Click(
        object sender, MouseButtonEventArgs e)
    {
        OpenClienteModal();
    }

    private void OpenClienteModal()
    {
        ResetValidationUI();

        TxtClienteNombre.Text =
            _activeSession.Customer.FullName == "Público General"
            ? string.Empty
            : _activeSession.Customer.FullName;

        TxtClienteDni.Text =
            _activeSession.Customer.Dni == "00000000"
            ? string.Empty
            : _activeSession.Customer.Dni;

        TxtClienteTelefono.Text =
            _activeSession.Customer.Phone == "-"
            ? string.Empty
            : _activeSession.Customer.Phone;

        TxtClienteDireccion.Text = string.Empty;
        TxtClienteCorreo.Text = string.Empty;

        SessionsListBox.Items.Refresh();

        ModalClienteOverlay.Visibility =
            Visibility.Visible;
    }

    private void BtnCloseModal_Click(
        object sender, RoutedEventArgs e)
    {
        ResetValidationUI();

        ModalClienteOverlay.Visibility =
            Visibility.Collapsed;
    }

    private void NumericOnly_PreviewTextInput(
        object sender, TextCompositionEventArgs e)
    {
        e.Handled =
            !Regex.IsMatch(e.Text, "^[0-9]+$");
    }

    private void DecimalOnly_PreviewTextInput(
        object sender, TextCompositionEventArgs e)
    {
        e.Handled =
            !Regex.IsMatch(e.Text, @"^[0-9\.]+$");
    }

    private void NumericOnly_Pasting(
        object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(typeof(string)))
        {
            string text =
                (string)e.DataObject.GetData(typeof(string));

            if (!Regex.IsMatch(text, "^[0-9]+$"))
                e.CancelCommand();
        }
        else
        {
            e.CancelCommand();
        }
    }

    private void InputCliente_TextChanged(
        object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            tb.ClearValue(Border.BorderBrushProperty);
        }

        if (BorderValidationError != null &&
            BorderValidationError.Visibility ==
                Visibility.Visible)
        {
            BorderValidationError.Visibility =
                Visibility.Collapsed;
        }
    }

    private void ResetValidationUI()
    {
        BorderValidationError.Visibility =
            Visibility.Collapsed;

        TxtValidationError.Text = string.Empty;

        TxtClienteNombre.ClearValue(
            Border.BorderBrushProperty);

        TxtClienteDni.ClearValue(
            Border.BorderBrushProperty);

        TxtClienteTelefono.ClearValue(
            Border.BorderBrushProperty);

        TxtClienteDireccion.ClearValue(
            Border.BorderBrushProperty);

        TxtClienteCorreo.ClearValue(
            Border.BorderBrushProperty);
    }

    private void ShowValidationError(
        string message,
        TextBox invalidControl)
    {
        TxtValidationError.Text =
            $"⚠️ {message}";

        BorderValidationError.Visibility =
            Visibility.Visible;

        invalidControl.BorderBrush = Brushes.Red;
        invalidControl.Focus();

        MessageBox.Show(
            message,
            "Error en Registro de Cliente",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private bool ValidateCustomerFields(
        out Customer customer)
    {
        customer = new Customer();

        ResetValidationUI();

        string nombre = TxtClienteNombre.Text.Trim();
        string dni = TxtClienteDni.Text.Trim();
        string telefono = TxtClienteTelefono.Text.Trim();

        if (string.IsNullOrWhiteSpace(nombre) ||
            nombre.Length < 3)
        {
            ShowValidationError(
                "Ingrese el nombre y apellido completo del cliente.",
                TxtClienteNombre);

            return false;
        }

        if (!Regex.IsMatch(dni, @"^\d{8}$"))
        {
            ShowValidationError(
                "El DNI debe contener exactamente 8 dígitos.",
                TxtClienteDni);

            return false;
        }

        if (telefono.Length > 0 && !Regex.IsMatch(telefono, @"^[0-9]{6,15}$"))
        {
            ShowValidationError(
                "Ingrese un número telefónico válido.",
                TxtClienteTelefono);

            return false;
        }

        customer = new Customer
        {
            FullName = nombre,
            Dni = dni,
            Phone = telefono,
            Address = "Mostrador",
            Email = string.Empty
        };

        return true;
    }

    private async void BtnBuscarCliente_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || _operacionCliente) return;
        string dni = TxtClienteDni.Text.Trim();
        if (!Regex.IsMatch(dni, @"^[0-9]{8}$"))
        { ShowValidationError("Ingresa un DNI de 8 dígitos.", TxtClienteDni); return; }
        _operacionCliente = true;
        ModalClienteOverlay.IsEnabled = false;
        try
        {
            var resultado = await _servicioCliente.BuscarDniAsync(dni);
            if (!resultado.Exitoso || resultado.Valor is null)
            {
                if (resultado.Error?.Codigo == CodigosErrorPos.NoEncontrado)
                { TxtClienteNombre.Clear(); TxtClienteTelefono.Clear(); }
                MessageBox.Show(resultado.Error?.Mensaje ?? "Cliente no encontrado.");
                return;
            }
            TxtClienteNombre.Text = resultado.Valor.Nombre;
            TxtClienteTelefono.Text = resultado.Valor.Telefono ?? string.Empty;
        }
        catch (Exception ex) { MessageBox.Show("No se pudo consultar el cliente: " + ex.Message); }
        finally { ModalClienteOverlay.IsEnabled = true; _operacionCliente = false; }
    }

    private async Task<Customer?> GuardarClienteSqliteAsync(Customer customer)
    {
        var anterior = await _servicioCliente.BuscarDniAsync(customer.Dni);
        int? id = null;
        if (anterior.Exitoso && anterior.Valor is ClienteDto existente)
        {
            id = existente.Id;
            if (existente.Nombre != customer.FullName || (existente.Telefono ?? "-") != customer.Phone)
                if (MessageBox.Show("El DNI ya existe. ¿Actualizar sus datos?", "Cliente", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return null;
        }
        else if (anterior.Error?.Codigo != CodigosErrorPos.NoEncontrado)
        { MessageBox.Show(anterior.Error?.Mensaje ?? "No se pudo consultar el cliente."); return null; }
        var resultado = await _servicioCliente.GestionarClienteAsync(new GestionarClienteRequest(id, "Dni", customer.Dni, customer.FullName, customer.Phone == "-" ? null : customer.Phone, null, null));
        if (!resultado.Exitoso || resultado.Valor is null)
        { MessageBox.Show(resultado.Error?.Mensaje ?? "No se pudo guardar el cliente."); return null; }
        customer.ClienteId = resultado.Valor.Id;
        customer.FullName = resultado.Valor.Nombre;
        customer.Phone = resultado.Valor.Telefono ?? "-";
        return customer;
    }

    private async Task GuardarClienteModalAsync(bool nuevaVenta)
    {
        if (_sesion is null || _operacionCliente || !ValidateCustomerFields(out Customer customer)) return;
        _operacionCliente = true;
        ModalClienteOverlay.IsEnabled = false;
        try
        {
            var guardado = await GuardarClienteSqliteAsync(customer);
            if (guardado is null) return;
            if (nuevaVenta)
            {
                var nueva = new SaleSession { SessionId = _sessionCounter++, IgvPercent = _activeSession.IgvPercent, Customer = guardado };
                _saleSessions.Add(nueva);
                SwitchToSession(nueva);
            }
            else _activeSession.Customer = guardado;
            UpdateSessionHeaderUI();
            SessionsListBox.Items.Refresh();
            ModalClienteOverlay.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { MessageBox.Show("No se pudo completar el registro: " + ex.Message); }
        finally { ModalClienteOverlay.IsEnabled = true; _operacionCliente = false; }
    }

    private async void BtnGuardarClienteActual_Click(object sender, RoutedEventArgs e) => await GuardarClienteModalAsync(false);
    private async void BtnNuevaMultiventa_Click(object sender, RoutedEventArgs e) => await GuardarClienteModalAsync(true);

    private void SessionsListBox_SelectionChanged(
        object sender, SelectionChangedEventArgs e)
    {
        if (SessionsListBox.SelectedItem
            is SaleSession selected)
        {
            SwitchToSession(selected);

            ModalClienteOverlay.Visibility =
                Visibility.Collapsed;

            SessionsListBox.SelectedItem = null;
        }
    }

    // =====================================================
    // PEDIDOS PARA LLEVAR
    // =====================================================

    private void BtnOpenTakeawayModal_Click(
        object sender, RoutedEventArgs e)
    {
        RbTakeawayBoleta.IsChecked =
            _activeSession.ComprobanteType != "Factura";

        RbTakeawayFactura.IsChecked =
            _activeSession.ComprobanteType == "Factura";

        TxtTakeawayNombre.Text =
            _activeSession.Customer.FullName == "Público General"
            ? string.Empty
            : _activeSession.Customer.FullName;

        TxtTakeawayDni.Text =
            _activeSession.Customer.Dni == "00000000"
            ? string.Empty
            : _activeSession.Customer.Dni;

        TxtTakeawayTelefono.Text =
            _activeSession.Customer.Phone == "-"
            ? string.Empty
            : _activeSession.Customer.Phone;

        TxtTakeawayDireccion.Text =
            _activeSession.Customer.Address == "Mostrador"
            ? string.Empty
            : _activeSession.Customer.Address;

        TxtTakeawayCorreo.Text =
            _activeSession.Customer.Email;

        TxtTakeawayRuc.Text =
            _activeSession.FacturaRuc;

        TxtTakeawayRazonSocial.Text =
            _activeSession.FacturaRazonSocial;

        TxtTakeawayDirFiscal.Text =
            _activeSession.FacturaDireccion;

        TakeawaySessionsListBox.Items.Refresh();

        ModalTakeawayOverlay.Visibility =
            Visibility.Visible;
    }

    private void BtnCloseTakeawayModal_Click(
        object sender, RoutedEventArgs e)
    {
        ModalTakeawayOverlay.Visibility =
            Visibility.Collapsed;
    }

    private void TakeawayDocType_Changed(
        object sender, RoutedEventArgs e)
    {
        if (PanelTakeawayFactura == null)
            return;

        PanelTakeawayFactura.Visibility =
            RbTakeawayFactura.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private bool ValidateTakeawayForm(
        out Customer customer,
        out string docType,
        out string ruc,
        out string razonSocial,
        out string dirFiscal)
    {
        customer = CreateDefaultCustomer();
        customer.Address = "Recojo en local";
        docType = InternalType;
        ruc = string.Empty;
        razonSocial = string.Empty;
        dirFiscal = string.Empty;

        string nombre = TxtTakeawayNombre.Text.Trim();
        string dni = TxtTakeawayDni.Text.Trim();
        string telefono = TxtTakeawayTelefono.Text.Trim();

        if (nombre.Length == 0 && dni.Length == 0 && telefono.Length == 0)
            return true; // Público general: ClienteId nulo, no crear un cliente ficticio.

        if (nombre.Length < 3)
        {
            MessageBox.Show("Ingrese el nombre del cliente o deje los datos vacíos para público general.");
            TxtTakeawayNombre.Focus();
            return false;
        }
        if (!Regex.IsMatch(dni, @"^\d{8}$") || dni == "00000000")
        {
            MessageBox.Show("Ingrese un DNI válido para el cliente identificado.");
            TxtTakeawayDni.Focus();
            return false;
        }
        if (telefono.Length > 0 && !Regex.IsMatch(telefono, @"^\d{6,15}$"))
        {
            MessageBox.Show("Ingrese un teléfono válido o deje ese campo vacío.");
            TxtTakeawayTelefono.Focus();
            return false;
        }
        customer = new Customer
        {
            FullName = nombre,
            Dni = dni,
            Phone = telefono.Length == 0 ? "-" : telefono,
            Address = "Recojo en local",
            Email = string.Empty
        };
        return true;
    }

    private async void BtnConvertCurrentToTakeaway_Click(
        object sender, RoutedEventArgs e)
    {
        if (ValidateTakeawayForm(
            out Customer cust,
            out string docType,
            out string ruc,
            out string razon,
            out string dirFiscal))
        {
            if (_sesion is null || _operacionCliente) return;
            _operacionCliente = true; ModalTakeawayOverlay.IsEnabled = false;
            try
            {
                if (cust.Dni != "00000000")
                {
                    var guardado = await GuardarClienteSqliteAsync(cust);
                    if (guardado is null) return;
                    cust = guardado;
                }
            }
            catch (Exception ex) { MessageBox.Show("No se pudo registrar cliente: " + ex.Message); return; }
            finally { _operacionCliente = false; ModalTakeawayOverlay.IsEnabled = true; }
            _activeSession.IsTakeaway = true;
            _activeSession.Customer = cust;
            _activeSession.ComprobanteType = docType;
            _activeSession.FacturaRuc = ruc;
            _activeSession.FacturaRazonSocial = razon;
            _activeSession.FacturaDireccion = dirFiscal;

            UpdateSessionHeaderUI();

            TakeawaySessionsListBox.Items.Refresh();
            SessionsListBox.Items.Refresh();

            ModalTakeawayOverlay.Visibility =
                Visibility.Collapsed;
        }
    }

    private async void BtnCreateNewTakeawaySession_Click(
        object sender, RoutedEventArgs e)
    {
        if (ValidateTakeawayForm(
            out Customer cust,
            out string docType,
            out string ruc,
            out string razon,
            out string dirFiscal))
        {
            if (_sesion is null || _operacionCliente) return;
            _operacionCliente = true; ModalTakeawayOverlay.IsEnabled = false;
            try
            {
                if (cust.Dni != "00000000")
                {
                    var guardado = await GuardarClienteSqliteAsync(cust);
                    if (guardado is null) return;
                    cust = guardado;
                }
            }
            catch (Exception ex) { MessageBox.Show("No se pudo registrar cliente: " + ex.Message); return; }
            finally { _operacionCliente = false; ModalTakeawayOverlay.IsEnabled = true; }
            var takeawaySession = new SaleSession
            {
                SessionId = _sessionCounter++,
                IsTakeaway = true,
                IgvPercent = _activeSession.IgvPercent,
                Customer = cust,
                ComprobanteType = docType,
                FacturaRuc = ruc,
                FacturaRazonSocial = razon,
                FacturaDireccion = dirFiscal
            };

            _saleSessions.Add(takeawaySession);

            SwitchToSession(takeawaySession);

            TakeawaySessionsListBox.Items.Refresh();
            SessionsListBox.Items.Refresh();

            ModalTakeawayOverlay.Visibility =
                Visibility.Collapsed;
        }
    }

    private void TakeawaySessionsListBox_SelectionChanged(
        object sender, SelectionChangedEventArgs e)
    {
        if (TakeawaySessionsListBox.SelectedItem
            is SaleSession selected)
        {
            SwitchToSession(selected);

            ModalTakeawayOverlay.Visibility =
                Visibility.Collapsed;

            TakeawaySessionsListBox.SelectedItem = null;
        }
    }

    // =====================================================
    // VENTANA COBRAR
    // =====================================================

    private void UpdateCheckoutSeriePreview()
    {
        if (TxtCheckoutSeriePreview != null)
            TxtCheckoutSeriePreview.Text = "INT-001: número asignado en SQLite al confirmar";
    }

    private void BtnOpenCheckoutModal_Click(object sender, RoutedEventArgs e)
    {
        if (_cobroIncierto) { ActualizarPanelCobroPendiente(); return; }
        if (_sesion == null || _operacionCatalogo || _operacionCliente || _procesandoCobro) return;
        if (_activeSession.Items.Count == 0) { MessageBox.Show("Agregue productos antes de cobrar."); return; }
        if (_activeSession.DiscountPercent != 0 || _activeSession.IgvPercent != 18m)
        { MessageBox.Show("Esta fase solo permite cobros sin descuento con IGV informativo de 18%."); return; }
        if (!_activeSession.Customer.ClienteId.HasValue && _activeSession.Customer.Dni != "00000000")
        { MessageBox.Show("Registre el cliente desde CLIENTE antes de cobrar."); return; }
        RecalculateTotals();
        RbBoleta.IsEnabled = false;
        RbFactura.IsEnabled = false;
        RbVentaInterna.IsChecked = true;
        TxtModalTotalCobrar.Text = $"S/ {_activeSession.CachedTotal:F2}";
        CmbPaymentMethod.SelectedIndex = 0;
        TxtMontoRecibido.Text = _activeSession.CachedTotal.ToString("F2", CultureInfo.InvariantCulture);
        ComprobanteType_Changed(this, e);
        TxtCheckoutSeriePreview.Text = "INT-001: número asignado en SQLite al confirmar";
        RecalculateVueltoOrTip();
        ModalCheckoutOverlay.Visibility = Visibility.Visible;
    }

    private void BtnCloseCheckoutModal_Click(
        object sender, RoutedEventArgs e)
    {
        ModalCheckoutOverlay.Visibility =
            Visibility.Collapsed;
    }

    private void ComprobanteType_Changed(
        object sender, RoutedEventArgs e)
    {
        if (PanelBoletaFields == null ||
            PanelFacturaFields == null ||
            PanelVentaInterna == null ||
            RbVentaInterna == null ||
            RbBoleta == null ||
            RbFactura == null ||
            BtnConfirmarPago == null)
            return;

        PanelBoletaFields.Visibility =
            RbBoleta.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;

        PanelFacturaFields.Visibility =
            RbFactura.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;

        PanelVentaInterna.Visibility =
            RbVentaInterna.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;

        BtnConfirmarPago.Content =
            RbVentaInterna.IsChecked == true
            ? "Registrar Venta Interna"
            : "Confirmar y registrar comprobante";

        UpdateCheckoutSeriePreview();
    }

    // =====================================================
    // MÉTODOS DE PAGO Y PROPINAS
    // =====================================================

    private void CmbPaymentMethod_SelectionChanged(
        object sender, SelectionChangedEventArgs e)
    {
        RecalculateVueltoOrTip();
    }

    private void TxtMontoRecibido_TextChanged(
        object sender, TextChangedEventArgs e)
    {
        RecalculateVueltoOrTip();
    }
    // =========================================================
    // VALIDACIÓN DE IMPORTES MONETARIOS
    // =========================================================

    private bool TryLeerMontoRecibido(out decimal monto)
    {
        monto = 0m;

        if (TxtMontoRecibido == null)
            return false;

        string texto = TxtMontoRecibido.Text
        .Trim()
        .Replace(",", ".");

        if (!Regex.IsMatch(texto, @"^[0-9]+(\.[0-9]{1,2})?$"))
        {
            return false;
        }

        return decimal.TryParse(
        texto,
        NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture,
        out monto
            ) && monto >= 0m;
    }
    private void RecalculateVueltoOrTip()
    {
        if (TxtVuelto == null ||
            _activeSession == null ||
            LblVueltoOPropina == null ||
            BannerCardTipInfo == null ||
            TxtMontoRecibido == null ||
            LblMontoRecibido == null ||
            CmbPaymentMethod == null)
        {
            return;
        }

        string metodo =
            (CmbPaymentMethod.SelectedItem as ComboBoxItem)
            ?.Content?.ToString() ?? string.Empty;

        bool esEfectivo =
            metodo == "Efectivo";

        bool esDigital =
            metodo == "Tarjeta" ||
            metodo == "Yape / Plin" ||
            metodo == "Yape" ||
            metodo == "Plin";

        decimal total =
            _activeSession.CachedTotal;

        BannerCardTipInfo.Visibility =
            Visibility.Collapsed;

        LblMontoRecibido.Text = esEfectivo
            ? "Monto Recibido (S/)"
            : "Monto Cobrado (S/)";

        LblVueltoOPropina.Text = esEfectivo
            ? "Vuelto (S/)"
            : "Validación de pago";

        if (!esEfectivo && !esDigital)
        {
            TxtVuelto.Text = "Seleccione método de pago";
            TxtVuelto.Foreground = Brushes.Red;

            return;
        }

        if (!TryLeerMontoRecibido(out decimal recibido))
        {
            TxtVuelto.Text = "Monto inválido";
            TxtVuelto.Foreground = Brushes.Red;

            return;
        }

        decimal diferencia = recibido - total;

        // =====================================================
        // PAGO EN EFECTIVO
        // =====================================================

        if (esEfectivo)
        {
            if (diferencia < 0m)
            {
                TxtVuelto.Text = "Falta monto";
                TxtVuelto.Foreground = Brushes.Red;

                return;
            }

            TxtVuelto.Text = $"S/ {diferencia:F2}";

            TxtVuelto.Foreground =
                CrearColor("#059669");

            return;
        }

        // =====================================================
        // PAGO DIGITAL
        // =====================================================

        if (recibido != total)
        {
            TxtVuelto.Text = "Importe incorrecto";

            TxtVuelto.Foreground =
           Brushes.Red;

            return;
        }

        TxtVuelto.Text = "Importe correcto";

        TxtVuelto.Foreground =
    CrearColor("#059669");
    }

    // =====================================================
    // CONSULTA SIMULADA RENIEC
    // =====================================================

    private void BtnConsultarReniec_Click(
        object sender, RoutedEventArgs e)
    {
        MessageBox.Show("La consulta RENIEC no está integrada. Registre los datos verificados desde CLIENTE.");
    }

    // =====================================================
    // CONSULTA SIMULADA SUNAT
    // =====================================================

    private void BtnConsultarSunat_Click(
        object sender, RoutedEventArgs e)
    {
        MessageBox.Show("La consulta SUNAT no está integrada. La emisión fiscal no está disponible.");
    }

    // =====================================================
    // CONFIRMAR Y REGISTRAR VENTA
    // =====================================================

    private async void BtnConfirmarPagoFinal_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion == null || _procesandoCobro || _cobroIncierto || _activeSession.Items.Count == 0) return;
        if (RbVentaInterna.IsChecked != true || _activeSession.DiscountPercent != 0 || _activeSession.IgvPercent != 18m)
        { MessageBox.Show("Solo se admite el registro interno sin descuento en esta fase."); return; }
        RecalculateTotals();
        decimal total = _activeSession.CachedTotal;
        string metodo = (CmbPaymentMethod.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
        if (!TryLeerMontoRecibido(out decimal recibido) || total <= 0 ||
            (metodo == "Efectivo" ? recibido < total : recibido != total) ||
            (metodo != "Efectivo" && metodo != "Tarjeta" && metodo != "Yape / Plin"))
        { MessageBox.Show("Revise el importe: efectivo suficiente o pago digital exacto."); return; }
        if (metodo != "Efectivo" && MessageBox.Show($"¿Verificó la recepción de S/ {total:F2} por {metodo}?",
            "Confirmar pago digital", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _procesandoCobro = true;
        IsEnabled = false;
        Guid op = Guid.NewGuid();
        try
        {
            var turno = await _servicioCaja.ConsultarTurnoAsync(_sesion);
            if (!turno.Exitoso || turno.Valor == null)
            { MessageBox.Show(turno.Error?.Mensaje ?? "Abra un turno de caja antes de cobrar."); return; }
            var lineas = _activeSession.Items.Select(i => new LineaCobroLocal(i.ProductId, i.Quantity, i.UnitPrice)).ToList();
            var solicitud = new CobroLocalRequest(op, turno.Valor.Id, _activeSession.Customer.ClienteId,
                _activeSession.IsTakeaway, lineas, total, new DatosCobroRequest(metodo, 0m, 0m, recibido, metodo != "Efectivo"), _activeSession.BorradorId);
            // Guardar el identificador ANTES de enviar la operación al servicio.
            // Si se cierra el POS o se pierde la respuesta, no se generará otro cobro.
            var pendiente = new OperacionCobroPendiente(op, _sesion.UsuarioId);
            _registroCobro.Guardar(pendiente);
            _operacionPendiente = pendiente;
            _sesionCobroPendiente = _activeSession;
            ModalCheckoutOverlay.Visibility = Visibility.Collapsed;
            ActualizarPanelCobroPendiente();

            var resultado = await _servicioCobro.ConfirmarCobroLocalAsync(solicitud, _sesion);
            if (!resultado.Exitoso || resultado.Valor is null)
            {
                TxtEstadoCobroPendiente.Text = (resultado.Error?.Mensaje ?? "No se recibió el resultado.") +
                    " Consulte el resultado antes de continuar.";
                return;
            }
            await RecuperarResultadoPendienteAsync(permitirLiberar: false);
        }
        catch (Exception ex)
        {
            if (_cobroIncierto)
            {
                ActualizarPanelCobroPendiente();
                TxtEstadoCobroPendiente.Text = "No se pudo completar la respuesta. Consulte el resultado con el mismo identificador.";
            }
            else
            {
                MessageBox.Show("No se envió el cobro: " + ex.Message);
            }
        }
        finally
        {
            IsEnabled = true;
            _procesandoCobro = false;
            if (_cobroIncierto) BtnConsultarCobroPendiente.Focus();
        }
    }

    private void ActualizarPanelCobroPendiente()
    {
        PanelCobroPendiente.Visibility = _cobroIncierto ? Visibility.Visible : Visibility.Collapsed;
        if (_operacionPendiente is null) return;
        TxtIdCobroPendiente.Text = _operacionPendiente.OperacionId.ToString();
        TxtEstadoCobroPendiente.Text = "Consulte el resultado de este cobro. No reciba ni registre otro pago mientras esté pendiente.";
        BtnConsultarCobroPendiente.Focus();
    }

    private async void BtnConsultarCobroPendiente_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || _procesandoCobro || !_cobroIncierto) return;
        _procesandoCobro = true;
        IsEnabled = false;
        try
        {
            await RecuperarResultadoPendienteAsync(permitirLiberar: true);
        }
        catch (Exception)
        {
            TxtEstadoCobroPendiente.Text = "No fue posible recuperar el resultado. Se conserva el identificador; vuelva a consultar.";
        }
        finally
        {
            IsEnabled = true;
            _procesandoCobro = false;
            if (_cobroIncierto) BtnConsultarCobroPendiente.Focus();
        }
    }

    private async Task RecuperarResultadoPendienteAsync(bool permitirLiberar)
    {
        var pendiente = _operacionPendiente;
        var sesion = _sesion;
        if (pendiente is null || sesion is null) return;
        // Consultar no ejecuta ConfirmarCobroLocalAsync ni genera otro GUID.
        var r = await _servicioCobro.RecuperarCobroLocalAsync(pendiente.OperacionId, sesion);
        if (!r.Exitoso || r.Valor is null)
        {
            TxtEstadoCobroPendiente.Text = r.Error?.Mensaje ?? "Resultado no disponible. Vuelva a consultar.";
            if (permitirLiberar && r.Error?.Codigo == CodigosErrorPos.NoEncontrado &&
                MessageBox.Show("SQLite no contiene una venta con esta operación. Si se recibió dinero o un pago digital, primero compruebe y concilie o devuelva ese pago.\n\n¿Confirma que NO existe ningún pago recibido pendiente de conciliación y desea liberar esta operación sin registrar otra venta?",
                    "Operación sin registro", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                _registroCobro.Eliminar(pendiente);
                _operacionPendiente = null;
                _sesionCobroPendiente = null;
                ActualizarPanelCobroPendiente();
            }
            return;
        }

        var recuperado = r.Valor;
        var v = recuperado.Venta;
        var sb = new StringBuilder();
        sb.AppendLine("SIS-RESTAURANT");
        sb.AppendLine("COMPROBANTE INTERNO - SIN VALIDEZ TRIBUTARIA");
        sb.AppendLine(v.SerieNumeroComprobante);
        sb.AppendLine($"Venta #{v.VentaId} | {recuperado.FechaEmisionUtc.AddHours(-5):dd/MM/yyyy HH:mm:ss} (Perú)");
        sb.AppendLine($"Estado: {recuperado.Estado}");
        sb.AppendLine($"Cliente: {recuperado.ClienteNombre}");
        foreach (var i in recuperado.Lineas)
            sb.AppendLine($"{i.Cantidad} x {i.NombreProducto}   S/ {i.Importe:F2}");
        sb.AppendLine($"Base informativa: S/ {v.BaseInformativa:F2}");
        sb.AppendLine($"IGV incluido (informativo 18%): S/ {v.ImpuestoInformativo:F2}");
        sb.AppendLine($"Total: S/ {v.TotalPagado:F2} | {recuperado.MetodoPago}");
        sb.AppendLine($"Recibido: S/ {recuperado.MontoRecibido:F2} | Vuelto: S/ {v.Vuelto:F2}");
        sb.AppendLine($"Operación: {pendiente.OperacionId}");
        _lastGeneratedSerieCorrelativo = v.SerieNumeroComprobante;
        TxtReceiptTitle.Text = recuperado.Estado == "Anulada" ? "Venta anulada recuperada de SQLite" : "Venta interna registrada en SQLite";
        TxtInvoiceDocumentContent.Text = sb.ToString();
        ModalCheckoutOverlay.Visibility = Visibility.Collapsed;

        // Tras reiniciar, los borradores ya fueron recuperados en el inicio de sesión.
        // No descartar otro carrito distinto al que originó el cobro.
        if (_sesionCobroPendiente is not null && ReferenceEquals(_activeSession, _sesionCobroPendiente))
        {
            if (_saleSessions.Count > 1)
            {
                _saleSessions.Remove(_activeSession);
                SwitchToSession(_saleSessions.First());
            }
            else ResetCurrentSessionForNewSale();
        }
        _sesionCobroPendiente = null;
        UpdateSessionHeaderUI();
        await LoadCatalogAsync();
        _registroCobro.Eliminar(pendiente);
        _operacionPendiente = null;
        ActualizarPanelCobroPendiente();
        ModalInvoicePreviewOverlay.Visibility = Visibility.Visible;
    }

    // =====================================================
    // IMPRESIÓN Y EXPORTACIÓN DEL TICKET
    // =====================================================

    private void BtnPrintOrExportPdf_Click(
        object sender, RoutedEventArgs e)
    {
        PrintDialog printDialog = new PrintDialog();

        if (printDialog.ShowDialog() == true)
        {
            printDialog.PrintVisual(
                PrintableReceiptArea,
                $"Registro_{_lastGeneratedSerieCorrelativo}");
        }
    }

    private void BtnExportTxtTicket_Click(
        object sender, RoutedEventArgs e)
    {
        var saveDialog = new SaveFileDialog
        {
            FileName =
                $"Registro_{_lastGeneratedSerieCorrelativo}.txt",

            Filter =
                "Archivo de Texto (*.txt)|*.txt"
        };

        if (saveDialog.ShowDialog() == true)
        {
            try
            {
                File.WriteAllText(
                    saveDialog.FileName,
                    TxtInvoiceDocumentContent.Text,
                    Encoding.UTF8);

                MessageBox.Show(
                    "Registro guardado correctamente.",
                    "Exportación Exitosa",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "No se pudo guardar el registro.\n" +
                    ex.Message);
            }
        }
    }

    private void BtnCloseInvoicePreview_Click(
        object sender, RoutedEventArgs e)
    {
        ModalInvoicePreviewOverlay.Visibility =
            Visibility.Collapsed;
    }

    // =====================================================
    // CANCELAR ORDEN
    // =====================================================

    private async void BtnCancelOrder_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || _procesandoCobro) return;
        if (_cobroIncierto) { ActualizarPanelCobroPendiente(); return; }
        if (MessageBox.Show("¿Descartar este pedido pendiente?", "Cancelar pedido", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        IsEnabled = false;
        try
        {
            if (_activeSession.BorradorId is int id)
            {
                var r = await _servicioBorradores.DescartarAsync(id, _sesion);
                if (!r.Exitoso) { MessageBox.Show(r.Error?.Mensaje ?? "No se pudo descartar."); return; }
            }
            if (_saleSessions.Count > 1) { _saleSessions.Remove(_activeSession); SwitchToSession(_saleSessions.First()); }
            else ResetCurrentSessionForNewSale();
            UpdateSessionHeaderUI();
        }
        finally { IsEnabled = true; }
    }

    private async Task<bool> RecuperarBorradoresAsync()
    {
        var r = await _servicioBorradores.ListarAsync(_sesion!);
        if (!r.Exitoso || r.Valor is null) { MessageBox.Show(r.Error?.Mensaje ?? "No se pudieron recuperar los pedidos."); return false; }
        _saleSessions.Clear();
        foreach (var x in r.Valor)
        {
            var b = x.Borrador;
            var c = b.ClienteId.HasValue ? new Customer { ClienteId = b.ClienteId, FullName = b.ClienteNombre ?? "Cliente", Dni = x.Documento ?? "", Phone = x.Telefono ?? "-", Address = b.EsParaLlevar ? "Recojo en local" : "Mostrador" } : CreateDefaultCustomer();
            if (b.EsParaLlevar) c.Address = "Recojo en local";
            _saleSessions.Add(new SaleSession { BorradorId = b.Id, SessionId = _sessionCounter++, IsTakeaway = b.EsParaLlevar, Customer = c, ComprobanteType = InternalType, Items = new ObservableCollection<CartItem>(b.Lineas.Select(l => new CartItem { ProductId = l.ProductoId, Name = l.NombreProducto, Quantity = l.Cantidad, UnitPrice = l.PrecioAplicado })), CachedTotal = b.ConsumoBruto });
        }
        if (_saleSessions.Count == 0) InitializeFirstSession();
        else SwitchToSession(_saleSessions.First());
        SessionsListBox.Items.Refresh();
        TakeawaySessionsListBox.Items.Refresh();
        return true;
    }

    private async void BtnGuardarPedidoSqlite_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || _procesandoCobro || _cobroIncierto || _operacionCliente) return;
        if (_activeSession.Items.Count == 0) { MessageBox.Show("Agregue productos."); return; }
        if (!_activeSession.Customer.ClienteId.HasValue && _activeSession.Customer.Dni != "00000000") { MessageBox.Show("Registre el cliente antes de guardar."); return; }
        IsEnabled = false;
        try
        {
            var r = await _servicioBorradores.GuardarAsync(_activeSession.BorradorId, _activeSession.Customer.ClienteId, _activeSession.IsTakeaway, _activeSession.Items.Select(i => new LineaCobroLocal(i.ProductId, i.Quantity, i.UnitPrice)).ToList(), _sesion);
            if (!r.Exitoso) { MessageBox.Show(r.Error?.Mensaje ?? "No se pudo guardar."); return; }
            _activeSession.BorradorId = r.Valor;
            UpdateSessionHeaderUI();
            SessionsListBox.Items.Refresh(); TakeawaySessionsListBox.Items.Refresh();
            MessageBox.Show($"Pedido #{r.Valor} guardado en SQLite. Guarde nuevamente si realiza cambios.");
        }
        finally { IsEnabled = true; }
    }

    private void ResetCurrentSessionForNewSale()
    {
        _activeSession.Items.Clear();
        _activeSession.BorradorId = null;

        _activeSession.DiscountPercent = 0;
        _activeSession.IsTakeaway = false;
        _activeSession.ComprobanteType = "Boleta";

        _activeSession.FacturaRuc = string.Empty;
        _activeSession.FacturaRazonSocial = string.Empty;
        _activeSession.FacturaDireccion = string.Empty;

        _activeSession.Customer =
            CreateDefaultCustomer();

        TxtDiscount.Text = "0";

        UpdateSessionHeaderUI();
        RecalculateTotals();

        SessionsListBox.Items.Refresh();
        TakeawaySessionsListBox.Items.Refresh();
    }

    // =====================================================
    // PANEL DE GERENCIA
    // =====================================================

    private void BtnAbrirCajaSqlite_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || _operacionCatalogo || _operacionCliente || _procesandoCobro) return;
        if (_cobroIncierto) { ActualizarPanelCobroPendiente(); return; }
        new CajaAperturaWindow(_servicioCaja, _sesion) { Owner = this }.ShowDialog();
    }

    private async void BtnOpenGerenciaModal_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || _consultandoGerencia || _operacionCatalogo || _operacionCliente || _procesandoCobro) return;
        if (!EsAdministrador) { MessageBox.Show("Gerencia requiere un administrador."); return; }
        var sesion = _sesion;
        _consultandoGerencia = true;
        try
        {
            var r = await _servicioGerencia.ConsultarAsync(sesion);
            if (_sesion != sesion) return;
            if (!r.Exitoso || r.Valor is null) { MessageBox.Show(r.Error?.Mensaje ?? "No se pudo leer SQLite."); return; }
            _ventasGerencia = r.Valor.Ventas.Select(v => new CompletedSaleRecord
            {
                Date = v.FechaPeru,
                DocType = InternalType,
                SerieCorrelativo = v.Comprobante,
                DocNumber = "No almacenado",
                ClientName = v.Cliente,
                PaymentMethod = v.MetodoPago,
                GrossAmount = v.Bruto,
                DiscountPercent = v.DescuentoPorcentaje,
                DiscountAmount = decimal.Round(v.Bruto * v.DescuentoPorcentaje / 100m, 2, MidpointRounding.AwayFromZero),
                Total = v.Consumo,
                TipAmount = v.Propina,
                SoldItems = v.Lineas.Select(l => new CartItem { ProductId = l.ProductoId, Name = l.Nombre, Quantity = l.Cantidad, UnitPrice = l.PrecioUnitario }).ToList()
                // IGV histórico no persistido: dejar nulo, no inferirlo.
            }).ToList();
            _cierresGerencia = r.Valor.Cierres.Select(c => new ShiftCloseRecord
            {
                ShiftNumber = c.TurnoId,
                CashierName = c.Usuario,
                ClosedAt = c.FechaPeru,
                TotalSales = c.VentasConfirmadasActuales,
                TotalTips = c.PropinasActuales,
                CashIn = c.Ingresos,
                CashOut = c.Egresos,
                FinalDrawer = c.Contado,
                InitialDrawer = c.Fondo,
                ExpectedDrawer = c.Esperado,
                Difference = c.Diferencia
            }).ToList();
            TxtGerenciaSeriesPreview.Text = "Administración de cuentas";
            ModalGerenciaOverlay.Visibility = Visibility.Visible;
        }
        finally { _consultandoGerencia = false; }
    }

    private async void BtnAnulaciones_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || !EsAdministrador || _procesandoCobro || _cobroIncierto || _operacionCatalogo || _operacionCliente) return;
        ModalGerenciaOverlay.Visibility = Visibility.Collapsed;
        new AnulacionesWindow(_servicioAnulacion, _servicioAutenticacion, _sesion) { Owner = this }.ShowDialog();
        await LoadCatalogAsync();
    }

    private void BtnUsuarios_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || !EsAdministrador || _procesandoCobro || _cobroIncierto || _operacionCatalogo || _operacionCliente) return;
        ModalGerenciaOverlay.Visibility = Visibility.Collapsed;
        new UsuariosWindow(_servicioUsuarios, _sesion) { Owner = this }.ShowDialog();
    }

    private void BtnRespaldo_Click(object sender, RoutedEventArgs e)
    {
        if (_sesion is null || !EsAdministrador || _procesandoCobro || _cobroIncierto || _operacionCatalogo || _operacionCliente) return;
        ModalGerenciaOverlay.Visibility = Visibility.Collapsed;
        new RespaldoWindow(_servicioRespaldo, _sesion) { Owner = this }.ShowDialog();
    }

    private void BtnCloseGerenciaModal_Click(
        object sender, RoutedEventArgs e)
    {
        ModalGerenciaOverlay.Visibility =
            Visibility.Collapsed;
    }

    // =====================================================
    // INGRESOS Y EGRESOS DE CAJA
    // =====================================================

    private void BtnOpenCashMovementFromGerencia_Click(
        object sender, RoutedEventArgs e)
    {
        ModalGerenciaOverlay.Visibility = Visibility.Collapsed;
        BtnAbrirCajaSqlite_Click(sender, e);
    }

    private void BtnCloseCashMovementModal_Click(
        object sender, RoutedEventArgs e)
    {
        ModalCashMovementOverlay.Visibility =
            Visibility.Collapsed;
    }

    private void BtnSaveCashMovement_Click(
        object sender, RoutedEventArgs e)
    {
        ModalCashMovementOverlay.Visibility = Visibility.Collapsed;
        BtnAbrirCajaSqlite_Click(sender, e);
    }

    // =====================================================
    // CIERRE DE CAJA
    // =====================================================

    private void BtnOpenCashCloseFromGerencia_Click(
        object sender, RoutedEventArgs e)
    {
        ModalGerenciaOverlay.Visibility = Visibility.Collapsed;
        BtnAbrirCajaSqlite_Click(sender, e);
    }

    private void BtnCloseCashCloseModal_Click(
        object sender, RoutedEventArgs e)
    {
        ModalCashCloseOverlay.Visibility =
            Visibility.Collapsed;
    }

    private void BtnConfirmarCierreCaja_Click(
        object sender, RoutedEventArgs e)
    {
        ModalCashCloseOverlay.Visibility = Visibility.Collapsed;
        BtnAbrirCajaSqlite_Click(sender, e);
    }

    // =====================================================
    // CONFIGURACIÓN DE SERIES
    // =====================================================

    private void BtnOpenSeriesConfigFromGerencia_Click(
        object sender, RoutedEventArgs e)
    {
        MessageBox.Show("La serie interna INT-001 se asigna en SQLite. La emisión fiscal no está integrada.");
    }

    private void BtnCloseSeriesConfigModal_Click(
        object sender, RoutedEventArgs e)
    {
        ModalSeriesConfigOverlay.Visibility =
            Visibility.Collapsed;
    }

    private void BtnSaveSeriesConfig_Click(
        object sender, RoutedEventArgs e)
    {
        ModalSeriesConfigOverlay.Visibility = Visibility.Collapsed;
        MessageBox.Show("La numeración interna se asigna en SQLite. La emisión fiscal no está integrada.");
    }

    // =====================================================
    // FILTROS DE FECHAS PARA REPORTES
    // =====================================================

    private bool FechaEnRango(
        DateTime fecha,
        DateTime? desde,
        DateTime? hasta)
    {
        return (!desde.HasValue ||
                fecha.Date >= desde.Value.Date)
            &&
               (!hasta.HasValue ||
                fecha.Date <= hasta.Value.Date);
    }

    private IEnumerable<CompletedSaleRecord>
        ObtenerVentasFiltradas(
            DateTime? desde,
            DateTime? hasta)
    {
        return _ventasGerencia.Where(s =>
            FechaEnRango(s.Date, desde, hasta));
    }

    // =====================================================
    // GENERAR BARRA DE FILTROS
    // =====================================================

    private void ConfigurarFiltroFechas(
        DataGrid tabla,
        Action<DateTime?, DateTime?> actualizar)
    {
        if (_filtrosReportes.TryGetValue(
            tabla, out var filtroExistente))
        {
            filtroExistente();
            return;
        }

        if (tabla.Parent is not Grid contenedor)
        {
            MessageBox.Show(
                "No se pudo crear el filtro de fechas.");

            actualizar(HoyPeru, HoyPeru);
            return;
        }

        int fila = Grid.GetRow(tabla);
        int columna = Grid.GetColumn(tabla);
        int filas = Grid.GetRowSpan(tabla);
        int columnas = Grid.GetColumnSpan(tabla);

        var panelPrincipal = new DockPanel
        {
            LastChildFill = true
        };

        Grid.SetRow(panelPrincipal, fila);
        Grid.SetColumn(panelPrincipal, columna);
        Grid.SetRowSpan(panelPrincipal, filas);
        Grid.SetColumnSpan(panelPrincipal, columnas);

        contenedor.Children.Remove(tabla);
        contenedor.Children.Add(panelPrincipal);

        var barraFiltros = new Border
        {
            Background = CrearColor("#F0FDFA"),
            BorderBrush = CrearColor("#CBD5E1"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 10)
        };

        DockPanel.SetDock(barraFiltros, Dock.Top);

        var contenido = new StackPanel();

        barraFiltros.Child = contenido;

        var titulo = new TextBlock
        {
            Text = "📅 FILTRAR REPORTE POR FECHAS",
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            Foreground = CrearColor("#0F766E"),
            Margin = new Thickness(0, 0, 0, 6)
        };

        contenido.Children.Add(titulo);

        var controles = new WrapPanel
        {
            Orientation = Orientation.Horizontal
        };

        contenido.Children.Add(controles);

        // ================= CALENDARIOS =================

        var fechaDesde = new DatePicker
        {
            Width = 130,
            Height = 32,
            SelectedDate = HoyPeru,
            SelectedDateFormat = DatePickerFormat.Short,

            Language =
                System.Windows.Markup.XmlLanguage
                .GetLanguage("es-PE")
        };

        var fechaHasta = new DatePicker
        {
            Width = 130,
            Height = 32,
            SelectedDate = HoyPeru,
            SelectedDateFormat = DatePickerFormat.Short,

            Language =
                System.Windows.Markup.XmlLanguage
                .GetLanguage("es-PE")
        };

        void AgregarCampo(
            string etiqueta,
            DatePicker campo)
        {
            var grupo = new StackPanel
            {
                Margin = new Thickness(0, 0, 10, 5)
            };

            grupo.Children.Add(new TextBlock
            {
                Text = etiqueta,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });

            grupo.Children.Add(campo);
            controles.Children.Add(grupo);
        }

        AgregarCampo("Fecha desde", fechaDesde);
        AgregarCampo("Fecha hasta", fechaHasta);

        DateTime? desdeAplicado = HoyPeru;
        DateTime? hastaAplicado = HoyPeru;

        var txtResultado = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = CrearColor("#6B7280"),
            Margin = new Thickness(0, 4, 0, 0)
        };

        contenido.Children.Add(txtResultado);

        void RefrescarReporte()
        {
            actualizar(
                desdeAplicado,
                hastaAplicado);

            string desdeTexto =
                desdeAplicado.HasValue
                ? desdeAplicado.Value.ToString("dd/MM/yyyy")
                : "Inicio del historial";

            string hastaTexto =
                hastaAplicado.HasValue
                ? hastaAplicado.Value.ToString("dd/MM/yyyy")
                : "Fin del historial";

            string periodoArchivo;

            if (!desdeAplicado.HasValue &&
                !hastaAplicado.HasValue)
            {
                periodoArchivo = "Todo";
            }
            else
            {
                periodoArchivo =
                    (desdeAplicado?.ToString("yyyyMMdd") ?? "Inicio")
                    + "_al_" +
                    (hastaAplicado?.ToString("yyyyMMdd") ?? "Fin");
            }

            _periodosReportes[tabla] =
                periodoArchivo;

            txtResultado.Text =
                $"Período: {desdeTexto} - {hastaTexto}" +
                $"   |   Registros encontrados: {tabla.Items.Count}";

            if (tabla.Items.Count > 0)
            {
                tabla.ScrollIntoView(tabla.Items[0]);
            }
            else
            {
                txtResultado.Text +=
                    "   |   No existen registros para estas fechas.";
            }
        }

        void AplicarFiltro()
        {
            DateTime? desde = fechaDesde.SelectedDate;
            DateTime? hasta = fechaHasta.SelectedDate;

            if (desde.HasValue &&
                hasta.HasValue &&
                desde.Value.Date > hasta.Value.Date)
            {
                MessageBox.Show(
                    "La fecha inicial no puede ser mayor " +
                    "que la fecha final.",
                    "Validación de Fechas",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);

                return;
            }

            desdeAplicado = desde;
            hastaAplicado = hasta;

            RefrescarReporte();
        }

        void MoverFecha(int dias)
        {
            try
            {
                DateTime? nuevaDesde = desdeAplicado;
                DateTime? nuevaHasta = hastaAplicado;

                if (!nuevaDesde.HasValue &&
                    !nuevaHasta.HasValue)
                {
                    nuevaDesde = HoyPeru;
                    nuevaHasta = HoyPeru;
                }

                DateTime? destinoDesde =
                    nuevaDesde?.AddDays(dias);

                DateTime? destinoHasta =
                    nuevaHasta?.AddDays(dias);

                fechaDesde.SelectedDate = destinoDesde;
                fechaHasta.SelectedDate = destinoHasta;

                AplicarFiltro();
            }
            catch (ArgumentOutOfRangeException)
            {
                MessageBox.Show(
                    "No se puede avanzar o retroceder más.");
            }
        }

        void AgregarBoton(
            string texto,
            Action accion,
            bool principal = false)
        {
            var boton = new Button
            {
                Content = texto,
                Height = 32,
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 15, 6, 5),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand
            };

            string estilo = principal
                ? "RedButtonStyle"
                : "OutlineRedButtonStyle";

            if (TryFindResource(estilo) is Style buttonStyle)
            {
                boton.Style = buttonStyle;
            }

            boton.Click += (s, e) => accion();

            controles.Children.Add(boton);
        }

        AgregarBoton(
            "◀ Anterior",
            () => MoverFecha(-1));

        AgregarBoton(
            "Hoy",
            () =>
            {
                fechaDesde.SelectedDate = HoyPeru;
                fechaHasta.SelectedDate = HoyPeru;
                AplicarFiltro();
            });

        AgregarBoton(
            "Siguiente ▶",
            () => MoverFecha(1));

        AgregarBoton(
            "7 días",
            () =>
            {
                fechaDesde.SelectedDate =
                    HoyPeru.AddDays(-6);

                fechaHasta.SelectedDate =
                    HoyPeru;

                AplicarFiltro();
            });

        AgregarBoton(
            "Este mes",
            () =>
            {
                fechaDesde.SelectedDate =
                    new DateTime(
                        HoyPeru.Year,
                        HoyPeru.Month,
                        1);

                fechaHasta.SelectedDate =
                    HoyPeru;

                AplicarFiltro();
            });

        AgregarBoton(
            "Todo",
            () =>
            {
                fechaDesde.SelectedDate = null;
                fechaHasta.SelectedDate = null;
                AplicarFiltro();
            });

        AgregarBoton(
            "🔍 Filtrar",
            AplicarFiltro,
            true);

        fechaDesde.DateValidationError += (s, e) =>
        {
            e.ThrowException = false;

            MessageBox.Show(
                "Ingrese una fecha inicial válida.",
                "Validación de Fecha",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        };

        fechaHasta.DateValidationError += (s, e) =>
        {
            e.ThrowException = false;

            MessageBox.Show(
                "Ingrese una fecha final válida.",
                "Validación de Fecha",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        };

        tabla.CanUserAddRows = false;

        tabla.EnableRowVirtualization = true;
        tabla.EnableColumnVirtualization = true;

        ScrollViewer.SetVerticalScrollBarVisibility(
            tabla,
            ScrollBarVisibility.Auto);

        ScrollViewer.SetHorizontalScrollBarVisibility(
            tabla,
            ScrollBarVisibility.Auto);

        panelPrincipal.Children.Add(barraFiltros);
        panelPrincipal.Children.Add(tabla);

        _filtrosReportes.Add(
            tabla,
            RefrescarReporte);

        RefrescarReporte();
    }

    private string ObtenerPeriodoArchivo(DataGrid tabla)
    {
        if (_periodosReportes.TryGetValue(
            tabla, out string? periodo))
        {
            return periodo;
        }

        return DateTime.Today.ToString("yyyyMMdd");
    }

    // =====================================================
    // REPORTE DE BOLETAS Y FACTURAS
    // =====================================================

    private void BtnOpenWinRepComprobantes_Click(
        object sender, RoutedEventArgs e)
    {
        MessageBox.Show("No hay emisión fiscal integrada. Consulte Ventas Internas.");
    }

    private void ActualizarReporteComprobantes(
        DateTime? desde,
        DateTime? hasta)
    {
        var comprobantes =
            ObtenerVentasFiltradas(desde, hasta)
                .Where(s =>
                    s.DocType == "Boleta" ||
                    s.DocType == "Factura")
                .OrderByDescending(s => s.Date)
                .ToList();

        DgComprobantes.ItemsSource =
            comprobantes;

        decimal totalBoletas = comprobantes
            .Where(s => s.DocType == "Boleta")
            .Sum(s => s.GrandTotal);

        decimal totalFacturas = comprobantes
            .Where(s => s.DocType == "Factura")
            .Sum(s => s.GrandTotal);

        decimal totalPropinas =
            comprobantes.Sum(s => s.TipAmount);

        decimal totalGeneral =
            totalBoletas + totalFacturas;

        TxtGerenciaTotalBoletas.Text =
            $"S/ {totalBoletas:F2}";

        TxtGerenciaTotalFacturas.Text =
            $"S/ {totalFacturas:F2}";

        TxtGerenciaTotalPropinas.Text =
            $"S/ {totalPropinas:F2}";

        TxtGerenciaTotalGeneral.Text =
            $"S/ {totalGeneral:F2}";
    }

    private void BtnCloseWinRepComprobantes_Click(
        object sender, RoutedEventArgs e)
    {
        ModalWinRepComprobantesOverlay.Visibility =
            Visibility.Collapsed;
    }

    // =====================================================
    // REPORTE DE VENTAS INTERNAS
    // =====================================================

    private void BtnOpenWinRepInternas_Click(
        object sender, RoutedEventArgs e)
    {
        ModalWinRepInternasOverlay.Visibility =
            Visibility.Visible;

        ConfigurarFiltroFechas(
            DgInternas,
            ActualizarReporteInternas);
    }

    private void ActualizarReporteInternas(
        DateTime? desde,
        DateTime? hasta)
    {
        var rows =
            ObtenerVentasFiltradas(desde, hasta)
                .Where(s => s.DocType == InternalType)
                .OrderByDescending(s => s.Date)
                .ToList();

        DgInternas.ItemsSource = rows;

        TxtInternasCantidad.Text =
            rows.Count.ToString();

        TxtInternasConsumo.Text =
            $"S/ {rows.Sum(s => s.Total):F2}";

        TxtInternasPropinas.Text =
            $"S/ {rows.Sum(s => s.TipAmount):F2}";

        TxtInternasTotal.Text =
            $"S/ {rows.Sum(s => s.GrandTotal):F2}";
    }

    private void BtnCloseWinRepInternas_Click(
        object sender, RoutedEventArgs e)
    {
        ModalWinRepInternasOverlay.Visibility =
            Visibility.Collapsed;
    }

    // =====================================================
    // REPORTE DE PRODUCTOS VENDIDOS
    // =====================================================

    private void BtnOpenWinRepProductos_Click(
        object sender, RoutedEventArgs e)
    {
        ModalWinRepProductosOverlay.Visibility =
            Visibility.Visible;

        ConfigurarFiltroFechas(
            DgProductosRanking,
            ActualizarReporteProductos);
    }

    private void ActualizarReporteProductos(
        DateTime? desde,
        DateTime? hasta)
    {
        var ventas =
            ObtenerVentasFiltradas(desde, hasta);

        var ranking = ventas
            .SelectMany(s => s.SoldItems)
            .GroupBy(i => new { i.ProductId, i.Name })
            .Select(g => new ProductSalesRankingItem
            {
                ProductName = g.Key.Name,

                TotalQuantity =
                    g.Sum(x => x.Quantity),

                TotalRevenue =
                    g.Sum(x => x.LineTotal)
            })
            .OrderByDescending(x => x.TotalQuantity)
            .ThenByDescending(x => x.TotalRevenue)
            .Select((item, index) =>
            {
                item.Rank = $"#{index + 1}";
                return item;
            })
            .ToList();

        DgProductosRanking.ItemsSource = ranking;
    }

    private void BtnCloseWinRepProductos_Click(
        object sender, RoutedEventArgs e)
    {
        ModalWinRepProductosOverlay.Visibility =
            Visibility.Collapsed;
    }

    // =====================================================
    // REPORTE DE CIERRES DE CAJA
    // =====================================================

    private void BtnOpenWinRepCierres_Click(
        object sender, RoutedEventArgs e)
    {
        ModalWinRepCierresOverlay.Visibility =
            Visibility.Visible;

        ConfigurarFiltroFechas(
            DgCierresTurno,
            ActualizarReporteCierres);
    }

    private void ActualizarReporteCierres(
        DateTime? desde,
        DateTime? hasta)
    {
        var cierres = _cierresGerencia
            .Where(c =>
                FechaEnRango(
                    c.ClosedAt,
                    desde,
                    hasta))
            .OrderByDescending(c => c.ClosedAt)
            .ToList();

        DgCierresTurno.ItemsSource = cierres;
    }

    private void BtnCloseWinRepCierres_Click(
        object sender, RoutedEventArgs e)
    {
        ModalWinRepCierresOverlay.Visibility =
            Visibility.Collapsed;
    }

    // =====================================================
    // EXPORTAR BOLETAS Y FACTURAS FILTRADAS
    // =====================================================

    private void BtnExportComprobantes_Click(
        object sender, RoutedEventArgs e)
    {
        var registros = DgComprobantes.Items
            .OfType<CompletedSaleRecord>()
            .ToList();

        if (registros.Count == 0)
        {
            MessageBox.Show(
                "No existen comprobantes para exportar " +
                "en las fechas seleccionadas.",
                "Exportar Excel",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            return;
        }

        ExportSales(
            "Boletas_Facturas_" +
            ObtenerPeriodoArchivo(DgComprobantes),

            registros);
    }

    // =====================================================
    // EXPORTAR VENTAS INTERNAS FILTRADAS
    // =====================================================

    private void BtnExportInternas_Click(
        object sender, RoutedEventArgs e)
    {
        var registros = DgInternas.Items
            .OfType<CompletedSaleRecord>()
            .ToList();

        if (registros.Count == 0)
        {
            MessageBox.Show(
                "No existen ventas internas para exportar " +
                "en las fechas seleccionadas.",
                "Exportar Excel",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            return;
        }

        ExportSales(
            "Ventas_Internas_" +
            ObtenerPeriodoArchivo(DgInternas),

            registros);
    }

    // =====================================================
    // EXPORTACIÓN CON DESGLOSE HISTÓRICO DEL IGV
    // =====================================================

    private void ExportSales(
        string name,
        IEnumerable<CompletedSaleRecord> sales)
    {
        var rows = sales
            .OrderByDescending(s => s.Date)
            .ToList();

        string[] headers =
        {
            "Fecha y Hora",
            "Tipo de Registro",
            "Serie y Correlativo",
            "Documento",
            "Cliente",
            "Método de Pago",
            "Importe bruto PEN",
            "Descuento %",
            "Descuento PEN",
            "IGV %",
            "Base imponible PEN",
            "IGV incluido PEN",
            "Consumo PEN",
            "Propina PEN",
            "Total PEN",
            "Ambiente"
        };

        var data = rows.Select(s => new object[]
        {
            s.Date.ToString("dd/MM/yyyy HH:mm:ss"),

            s.DocType,

            s.SerieCorrelativo,

            s.DocNumber,

            s.ClientName,

            s.PaymentMethod,

            (object?)s.GrossAmount ?? string.Empty,

            (object?)s.DiscountPercent ?? string.Empty,

            (object?)s.DiscountAmount ?? string.Empty,

            (object?)s.IgvPercent ?? string.Empty,

            (object?)s.TaxableBase ?? string.Empty,

            (object?)s.TaxAmount ?? string.Empty,

            s.Total,

            s.TipAmount,

            s.GrandTotal,

            "SQLITE"
        });

        ExportExcel(
            name,
            headers,
            data);
    }

    // =====================================================
    // EXPORTAR PRODUCTOS
    // =====================================================

    private void BtnExportProductos_Click(
        object sender, RoutedEventArgs e)
    {
        var registros = DgProductosRanking.Items
            .OfType<ProductSalesRankingItem>()
            .ToList();

        if (registros.Count == 0)
        {
            MessageBox.Show(
                "No existen productos vendidos " +
                "en las fechas seleccionadas.",
                "Exportar Excel",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            return;
        }

        string[] headers =
        {
            "Puesto",
            "Producto",
            "Cantidad Vendida",
            "Importe Bruto PEN"
        };

        var data = registros.Select(r => new object[]
        {
            r.Rank,
            r.ProductName,
            r.TotalQuantity,
            r.TotalRevenue
        });

        ExportExcel(
            "Reporte_Productos_" +
            ObtenerPeriodoArchivo(DgProductosRanking),

            headers,

            data);
    }

    // =====================================================
    // EXPORTAR CIERRES DE CAJA
    // =====================================================

    private void BtnExportCierres_Click(
        object sender, RoutedEventArgs e)
    {
        var registros = DgCierresTurno.Items
            .OfType<ShiftCloseRecord>()
            .ToList();

        if (registros.Count == 0)
        {
            MessageBox.Show(
                "No existen cierres de caja " +
                "en las fechas seleccionadas.",
                "Exportar Excel",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            return;
        }

        string[] headers =
        {
            "Turno",
            "Cajero",
            "Fecha y Hora",
            "Ventas confirmadas actuales PEN",
            "Propinas actuales PEN",
            "Ingresos PEN",
            "Egresos PEN",
            "Fondo inicial PEN",
            "Efectivo esperado PEN",
            "Efectivo contado PEN",
            "Diferencia PEN"
        };

        var data = registros.Select(s => new object[]
        {
            s.ShiftNumber,
            s.CashierName,
            s.ClosedAt.ToString("dd/MM/yyyy HH:mm:ss"),
            s.TotalSales,
            s.TotalTips,
            s.CashIn,
            s.CashOut,
            s.InitialDrawer, s.ExpectedDrawer, s.FinalDrawer, s.Difference
        });

        ExportExcel(
            "Reporte_Cierre_Caja_" +
            ObtenerPeriodoArchivo(DgCierresTurno),

            headers,

            data);
    }

    // =====================================================
    // GENERADOR DE ARCHIVOS EXCEL XLSX
    // =====================================================

    private void ExportExcel(
        string name,
        string[] headers,
        IEnumerable<object[]> data)
    {
        var dialog = new SaveFileDialog
        {
            Filter =
                "Archivo Excel (*.xlsx)|*.xlsx",

            DefaultExt = ".xlsx",

            AddExtension = true,

            FileName =
                name + ".xlsx"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            XNamespace ns =
                "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

            XNamespace rel =
                "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

            XNamespace pkg =
                "http://schemas.openxmlformats.org/package/2006/relationships";

            XNamespace ct =
                "http://schemas.openxmlformats.org/package/2006/content-types";

            var sheetData =
                new XElement(ns + "sheetData");

            int rowNumber = 0;

            var allRows = new[]
            {
                headers.Cast<object>().ToArray()
            }.Concat(data);

            foreach (var row in allRows)
            {
                rowNumber++;

                var element = new XElement(
                    ns + "row",
                    new XAttribute("r", rowNumber));

                for (int col = 0; col < row.Length; col++)
                {
                    object value = row[col];

                    string cellReference =
                        ObtenerColumnaExcel(col + 1) +
                        rowNumber;

                    var cell = new XElement(
                        ns + "c",

                        new XAttribute(
                            "r",
                            cellReference));

                    if (value is decimal ||
                        value is int ||
                        value is double)
                    {
                        cell.Add(
                            new XElement(
                                ns + "v",

                                Convert.ToString(
                                    value,
                                    CultureInfo.InvariantCulture)));
                    }
                    else
                    {
                        cell.Add(
                            new XAttribute(
                                "t",
                                "inlineStr"),

                            new XElement(
                                ns + "is",

                                new XElement(
                                    ns + "t",

                                    Convert.ToString(value)
                                    ?? string.Empty)));
                    }

                    element.Add(cell);
                }

                sheetData.Add(element);
            }

            using (var stream = new FileStream(
                dialog.FileName,
                FileMode.Create))

            using (var archive = new ZipArchive(
                stream,
                ZipArchiveMode.Create))
            {
                void Part(
                    string path,
                    XElement xml)
                {
                    using var s =
                        archive.CreateEntry(path).Open();

                    new XDocument(xml).Save(s);
                }

                XElement Relationship(
                    string id,
                    string kind,
                    string target)
                {
                    return new XElement(
                        pkg + "Relationship",

                        new XAttribute("Id", id),

                        new XAttribute(
                            "Type",
                            rel.NamespaceName + "/" + kind),

                        new XAttribute("Target", target));
                }

                Part(
                    "[Content_Types].xml",

                    new XElement(
                        ct + "Types",

                        new XElement(
                            ct + "Default",

                            new XAttribute(
                                "Extension", "rels"),

                            new XAttribute(
                                "ContentType",
                                "application/vnd.openxmlformats-package.relationships+xml")),

                        new XElement(
                            ct + "Default",

                            new XAttribute(
                                "Extension", "xml"),

                            new XAttribute(
                                "ContentType",
                                "application/xml")),

                        new XElement(
                            ct + "Override",

                            new XAttribute(
                                "PartName",
                                "/xl/workbook.xml"),

                            new XAttribute(
                                "ContentType",
                                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),

                        new XElement(
                            ct + "Override",

                            new XAttribute(
                                "PartName",
                                "/xl/worksheets/sheet1.xml"),

                            new XAttribute(
                                "ContentType",
                                "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"))
                    ));

                Part(
                    "_rels/.rels",

                    new XElement(
                        pkg + "Relationships",

                        Relationship(
                            "rId1",
                            "officeDocument",
                            "xl/workbook.xml")));

                var sheetDefinition = new XElement(
                    ns + "sheet",

                    new XAttribute(
                        "name",
                        "Reporte"),

                    new XAttribute(
                        "sheetId", "1"),

                    new XAttribute(
                        rel + "id", "rId1"));

                var workbook = new XElement(
                    ns + "workbook",

                    new XAttribute(
                        XNamespace.Xmlns + "r",
                        rel.NamespaceName),

                    new XElement(
                        ns + "sheets",
                        sheetDefinition));

                Part(
                    "xl/workbook.xml",
                    workbook);

                Part(
                    "xl/_rels/workbook.xml.rels",

                    new XElement(
                        pkg + "Relationships",

                        Relationship(
                            "rId1",
                            "worksheet",
                            "worksheets/sheet1.xml")));

                var columns = new XElement(
                    ns + "cols",

                    new XElement(
                        ns + "col",

                        new XAttribute("min", 1),

                        new XAttribute(
                            "max",
                            headers.Length),

                        new XAttribute(
                            "width", 24),

                        new XAttribute(
                            "customWidth", 1)));

                string ultimaColumna =
                    ObtenerColumnaExcel(headers.Length);

                var autoFilter = new XElement(
                    ns + "autoFilter",

                    new XAttribute(
                        "ref",
                        "A1:" +
                        ultimaColumna +
                        rowNumber));

                var sheetViews = new XElement(
                    ns + "sheetViews",

                    new XElement(
                        ns + "sheetView",

                        new XAttribute(
                            "workbookViewId", 0),

                        new XElement(
                            ns + "pane",

                            new XAttribute(
                                "ySplit", 1),

                            new XAttribute(
                                "topLeftCell", "A2"),

                            new XAttribute(
                                "activePane", "bottomLeft"),

                            new XAttribute(
                                "state", "frozen"))));

                var worksheet = new XElement(
                    ns + "worksheet",

                    sheetViews,

                    columns,

                    sheetData,

                    autoFilter);

                Part(
                    "xl/worksheets/sheet1.xml",

                    worksheet);
            }

            MessageBox.Show(
                "Reporte Excel generado correctamente.\n\n" +
                $"Registros exportados: {rowNumber - 1}\n\n" +
                $"Archivo: {dialog.FileName}",
                "Exportación Exitosa",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "No se pudo exportar el reporte.\n\n" +
                ex.Message,
                "Error de Exportación",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private string ObtenerColumnaExcel(int numero)
    {
        string columna = string.Empty;

        while (numero > 0)
        {
            numero--;

            columna =
                (char)('A' + (numero % 26)) +
                columna;

            numero /= 26;
        }

        return columna;
    }
}

// =========================================================
// MODELOS DE DATOS
// =========================================================

// ================= PRODUCTO =================

public class Product
{
    public int Id { get; set; }

    public string Name { get; set; }
        = string.Empty;

    public decimal Price { get; set; }

    public int Stock { get; set; }

    public string StockText => $"Stock: {Stock}";

    public string Category { get; set; }
        = string.Empty;

    public string Icon { get; set; }
        = "☕";

    public bool IsActive { get; set; }
        = true;

    public string PriceFormatted =>
        $"S/ {Price:F2}";

    public double CardOpacity =>
        IsActive ? 1.0 : 0.55;

    public string StatusBadgeText =>
        IsActive ? "ACTIVO" : "INACTIVO";

    public Brush StatusBadgeBg => IsActive

        ? new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(
                "#D1FAE5"))

        : new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(
                "#E5E7EB"));

    public Brush StatusBadgeFg => IsActive

        ? new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(
                "#065F46"))

        : new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(
                "#374151"));
}

// ================= CARRITO =================

public class CartItem : INotifyPropertyChanged
{
    private int _quantity;

    public int ProductId { get; set; }

    public string Name { get; set; }
        = string.Empty;

    public decimal UnitPrice { get; set; }

    public int Quantity
    {
        get => _quantity;

        set
        {
            _quantity = value;

            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(
                    nameof(Quantity)));

            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(
                    nameof(LineTotal)));

            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(
                    nameof(LineTotalFormatted)));
        }
    }

    public decimal LineTotal =>
        UnitPrice * Quantity;

    public string LineTotalFormatted =>
        $"S/ {LineTotal:F2}";

    public event PropertyChangedEventHandler?
        PropertyChanged;
}

// ================= CLIENTE =================

public class Customer
{
    public int? ClienteId { get; set; }
    public string FullName { get; set; }
        = string.Empty;

    public string Dni { get; set; }
        = string.Empty;

    public string Phone { get; set; }
        = string.Empty;

    public string Address { get; set; }
        = string.Empty;

    public string Email { get; set; }
        = string.Empty;
}

// =========================================================
// SESIÓN DE VENTA
// NUEVAS PROPIEDADES PARA IGV Y DESCUENTOS
// =========================================================

public class SaleSession
{
    public int SessionId { get; set; }
    public int? BorradorId { get; set; }

    public bool IsTakeaway { get; set; }
        = false;

    public Customer Customer { get; set; }
        = new Customer();

    public ObservableCollection<CartItem> Items { get; set; }
        = new ObservableCollection<CartItem>();

    public decimal DiscountPercent { get; set; }
        = 0m;

    public decimal IgvPercent { get; set; }
        = 18m;

    // Importe bruto de los productos.

    public decimal GrossAmount { get; set; }

    // Importe del descuento aplicado.

    public decimal DiscountAmount { get; set; }

    // Base imponible sin impuesto.

    public decimal TaxableBase { get; set; }

    // Importe del IGV incluido.

    public decimal TaxAmount { get; set; }

    // Total final de la venta.

    public decimal CachedTotal { get; set; }
        = 0m;

    public string ComprobanteType { get; set; }
        = "Boleta";

    public string FacturaRuc { get; set; }
        = string.Empty;

    public string FacturaRazonSocial { get; set; }
        = string.Empty;

    public string FacturaDireccion { get; set; }
        = string.Empty;

    public string SessionTitle =>
        IsTakeaway
        ? $"🛵 Para Llevar #{SessionId}"
        : $"☕ Venta #{SessionId}";

    public string CustomerSummary =>
        $"{Customer.FullName} (DNI: {Customer.Dni})";

    public string ItemsCountText =>
        $"{Items.Sum(i => i.Quantity)} ítems • " +
        $"{ComprobanteType} • Tel: {Customer.Phone}";

    public string SessionTotalFormatted =>
        $"S/ {CachedTotal:F2}";
}

// =========================================================
// HISTORIAL DE VENTAS
// CONSERVAR IMPORTES Y DESCUENTOS APLICADOS
// =========================================================

public class CompletedSaleRecord
{
    public DateTime Date { get; set; }

    public string DocType { get; set; }
        = "Boleta";

    public string SerieCorrelativo { get; set; }
        = string.Empty;

    public string DocNumber { get; set; }
        = string.Empty;

    public string ClientName { get; set; }
        = string.Empty;

    public string PaymentMethod { get; set; }
        = "Efectivo";

    // Los registros anteriores conservan sus importes.
    // Null significa que no existe un desglose histórico.

    public decimal? GrossAmount { get; set; }

    public decimal? DiscountPercent { get; set; }

    public decimal? DiscountAmount { get; set; }

    public decimal? IgvPercent { get; set; }

    public decimal? TaxableBase { get; set; }

    public decimal? TaxAmount { get; set; }

    public decimal Total { get; set; }

    public decimal TipAmount { get; set; }
        = 0m;

    public bool IsClosedInShift { get; set; }
        = false;

    public List<CartItem> SoldItems { get; set; }
        = new List<CartItem>();

    public decimal GrandTotal =>
        Total + TipAmount;

    public string DateFormatted =>
        Date.ToString("dd/MM/yyyy HH:mm");

    public string TotalFormatted =>
        $"S/ {Total:F2}";

    public string TipFormatted =>
        $"S/ {TipAmount:F2}";

    public string GrandTotalFormatted =>
        $"S/ {GrandTotal:F2}";
}

// ================= MOVIMIENTOS DE CAJA =================

public class CashMovementRecord
{
    public DateTime Timestamp { get; set; }

    public bool IsIngreso { get; set; }

    public decimal Amount { get; set; }

    public string Reason { get; set; }
        = string.Empty;

    public string SummaryText =>
        $"{(IsIngreso ? "📥 Ingreso" : "📤 Egreso")} " +
        $"({Timestamp:HH:mm}): {Reason}";

    public string AmountFormatted =>
        $"{(IsIngreso ? "+" : "-")} S/ {Amount:F2}";

    public Brush AmountColor => IsIngreso

        ? new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(
                "#059669"))

        : new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(
                "#DC2626"));
}

// ================= RANKING DE PRODUCTOS =================

public class ProductSalesRankingItem
{
    public string Rank { get; set; }
        = string.Empty;

    public string ProductName { get; set; }
        = string.Empty;

    public int TotalQuantity { get; set; }

    public decimal TotalRevenue { get; set; }

    public string TotalRevenueFormatted =>
        $"S/ {TotalRevenue:F2}";
}

// ================= HISTORIAL DE CIERRES =================

public class ShiftCloseRecord
{
    public int ShiftNumber { get; set; }

    public string CashierName { get; set; }
        = string.Empty;

    public DateTime ClosedAt { get; set; }

    public decimal TotalSales { get; set; }

    public decimal TotalTips { get; set; }

    public decimal CashIn { get; set; }

    public decimal CashOut { get; set; }

    public decimal FinalDrawer { get; set; }
    public decimal InitialDrawer { get; set; }
    public decimal ExpectedDrawer { get; set; }
    public decimal Difference { get; set; }

    public string ShiftTitle =>
        $"Turno #{ShiftNumber}";

    public string ClosedAtFormatted =>
        ClosedAt.ToString("dd/MM/yyyy HH:mm");

    public string TotalSalesFormatted =>
        $"S/ {TotalSales:F2}";

    public string TotalTipsFormatted =>
        $"S/ {TotalTips:F2}";

    public string CashInFormatted =>
        $"S/ {CashIn:F2}";

    public string CashOutFormatted =>
        $"S/ {CashOut:F2}";

    public string FinalDrawerFormatted =>
        $"S/ {FinalDrawer:F2}";
}

