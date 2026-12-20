using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CafeDeMamaOliPOS;
using Microsoft.Data.Sqlite;
using PosCafeteria.Infraestructura.Servicios;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var archivo = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        try
        {
            var empresa = Guid.NewGuid();
            var sede = Guid.NewGuid();
            var caja = Guid.NewGuid();
            using (var db = new SqliteConnection($"Data Source={archivo};Pooling=False"))
            {
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = File.ReadAllText("datos/sqlite/002_pedidos_pos.sql");
                cmd.ExecuteNonQuery();
                cmd.CommandText = "INSERT INTO OrigenPedidosQr VALUES(1,$e,$s,$c,1)";
                cmd.Parameters.AddWithValue("$e", empresa.ToString());
                cmd.Parameters.AddWithValue("$s", sede.ToString());
                cmd.Parameters.AddWithValue("$c", caja.ToString());
                cmd.ExecuteNonQuery();
                foreach (var mesa in new[] { 8, 12, 4 })
                {
                    var id = Guid.NewGuid();
                    var estado = mesa == 4 ? "Aceptado" : "Enviado";
                    var datos = new { id, numero = $"QR-0000000000{mesa:00}", mesaNumero = mesa,
                        salon = mesa == 12 ? "Principal" : "Terraza", registradoUtc = DateTimeOffset.UtcNow.AddMinutes(mesa == 4 ? -20 : -mesa),
                        moneda = "PEN", total = mesa == 8 ? 48 : 32, estado, estadoPago = "PendienteEnCaja",
                        comentario = "Traer los platos juntos",
                        lineas = mesa != 8 ? new[] { new LineaPedidoQr("Lomo saltado", 1, 32, 32, "") } : new[] {
                            new LineaPedidoQr("Lomo saltado", 1, 32, 32, "Sin cebolla"),
                            new LineaPedidoQr("Chicha morada", 2, 8, 16, "") } };
                    cmd.Parameters.Clear();
                    cmd.CommandText = "INSERT INTO PedidoQrLocal(Id,Version,Estado,Datos) VALUES($id,1,$estado,$datos)";
                    cmd.Parameters.AddWithValue("$id", id.ToString());
                    cmd.Parameters.AddWithValue("$estado", estado);
                    cmd.Parameters.AddWithValue("$datos", JsonSerializer.Serialize(datos));
                    cmd.ExecuteNonQuery();
                }
            }

            var app = new Application();
            var ventana = new PedidosQrWindow(new BandejaQrLocal(archivo, empresa, sede, caja),
                () => "Consulta de pedidos completada.");
            ventana.Loaded += async (_, _) =>
            {
                try
                {
                    var lista = (ListBox)ventana.FindName("Lista");
                    var acciones = (StackPanel)ventana.FindName("Acciones");
                    for (var i = 0; i < 100 && lista.Items.Count != 3; i++) await Task.Delay(100);
                    if (lista.Items.Count != 3 || !acciones.IsVisible)
                        throw new InvalidOperationException("Falta el detalle del pedido pendiente.");
                    ventana.UpdateLayout();
                    var panel = (FrameworkElement)ventana.Content;
                    var imagen = new RenderTargetBitmap((int)panel.ActualWidth, (int)panel.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    imagen.Render(panel);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(imagen));
                    using (var salida = File.Create("pedidos-qr.png")) png.Save(salida);
                    var buscar = (TextBox)ventana.FindName("Buscar");
                    buscar.Text = "Mesa 04";
                    if (lista.Items.Count != 1 || acciones.IsVisible) throw new InvalidOperationException("Filtro por mesa");
                    buscar.Clear();
                    ((ComboBox)ventana.FindName("Filtro")).SelectedIndex = 1;
                    if (lista.Items.Count != 2 || !acciones.IsVisible) throw new InvalidOperationException("Filtro de pendientes");
                    Console.WriteLine("OK bandeja WPF, búsqueda, filtros y acciones");
                    app.Shutdown(0);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            };
            return app.Run(ventana);
        }
        finally { File.Delete(archivo); }
    }
}
