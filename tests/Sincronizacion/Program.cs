using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PosCafeteria.Infraestructura.Servicios;

// Solo se ejecuta contra la instancia descartable de verificar.sh.
if (Environment.GetEnvironmentVariable("SIS_PRUEBA_SYNC") != "sis_prueba")
    throw new InvalidOperationException("Usar bash datos/verificar.sh.");

var raiz = new Uri("http://127.0.0.1:5196/");
var empresa = Guid.Parse("38b2ebbc-9f63-572d-9b8d-e9466c703ee5");
var sucursal = Guid.Parse("8a6e3396-bc1b-5318-b839-8271de4df195");
var dispositivo = Guid.Parse("218d7225-a36b-5649-aa84-6947308d5bd0");
var clave = new string('1', 64);
var ruta = Path.Combine(Path.GetTempPath(), $"sis-{Guid.NewGuid():N}.db");
const string eventos = "api/v1/pos/eventos";
using var http = new HttpClient { BaseAddress = raiz };

static void Verificar(bool ok, string motivo)
{
    if (!ok) throw new InvalidOperationException(motivo);
}

void Sql(string sql)
{
    using var db = new SqliteConnection($"Data Source={ruta};Pooling=False");
    db.Open();
    using var cmd = db.CreateCommand();
    cmd.CommandText = sql;
    cmd.ExecuteNonQuery();
}

async Task<JsonElement> Caja(string rutaApi, char credencial, object? datos = null,
    HttpStatusCode esperado = HttpStatusCode.OK)
{
    using var peticion = new HttpRequestMessage(datos == null ? HttpMethod.Get : HttpMethod.Post, rutaApi);
    peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new string(credencial, 64));
    if (datos != null) peticion.Content = JsonContent.Create(datos);
    using var respuesta = await http.SendAsync(peticion);
    Verificar(respuesta.StatusCode == esperado, $"Respuesta de POS inesperada: {respuesta.StatusCode}");
    return esperado == HttpStatusCode.OK ? await respuesta.Content.ReadFromJsonAsync<JsonElement>() : default;
}

async Task<Guid> Crear()
{
    var qr = new { token = string.Concat(Enumerable.Repeat("ab", 32)) };
    using var sesion = await http.PostAsJsonAsync("api/v1/public/mesa/sesion", qr);
    var s = await sesion.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    using var peticion = new HttpRequestMessage(HttpMethod.Post, "api/v1/public/pedidos");
    peticion.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.GetProperty("token").GetString());
    peticion.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
    peticion.Content = JsonContent.Create(new
    {
        sesionMesaId = s.GetProperty("sesionMesaId"), sesionComensalId = s.GetProperty("sesionComensalId"),
        versionCarta = 1, medioPago = "caja",
        lineas = new[] { new { productoId = "44fbde80-8a40-5d89-8366-5d80da724bce", cantidad = 2 } }
    });
    using var respuesta = await http.SendAsync(peticion);
    var datos = await respuesta.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    return datos.GetProperty("id").GetGuid();
}

try
{
    Sql(File.ReadAllText("datos/sqlite/002_pedidos_pos.sql"));
    var local = new BandejaQrLocal(ruta, empresa, sucursal, dispositivo);
    var inicial = (await Caja(eventos, '1')).GetProperty("eventos");
    Verificar(inicial.GetArrayLength() == 6, "Faltan eventos iniciales");
    var confirmar = eventos + "/" + inicial[0].GetProperty("id").GetGuid() + "/confirmar";
    await Caja(confirmar, '2', new { }, HttpStatusCode.NotFound);
    await Caja(eventos, '3', esperado: HttpStatusCode.Unauthorized);
    Verificar((await Caja(eventos, '2')).GetProperty("eventos").GetArrayLength() == 0, "Otra sucursal");
    var a = await Crear();
    var b = await Crear();
    using (var sync = new SincronizadorPedidos(local, raiz, clave))
    {
        Sql("CREATE TRIGGER detener BEFORE INSERT ON PedidoQrLocal BEGIN SELECT RAISE(ABORT,'prueba'); END;");
        try { await sync.SincronizarAsync(); throw new Exception("Debió fallar la escritura"); }
        catch (SqliteException) { }
        Verificar((await Caja(eventos, '1')).GetProperty("eventos").GetArrayLength() == 8, "Acuse prematuro");
        Sql("DROP TRIGGER detener");
        await sync.SincronizarAsync();
        Verificar(local.Leer().Count == 5, "Versiones duplicadas");
        await Caja(confirmar, '1', new { }, HttpStatusCode.NoContent);
        Verificar((await Caja(eventos, '1')).GetProperty("eventos").GetArrayLength() == 0, "Acuse incompleto");
        Verificar((await Caja(eventos, '4')).GetProperty("eventos").GetArrayLength() == 8, "Otra caja perdió eventos");
    }
    var otraEmpresa = new BandejaQrLocal(ruta, Guid.NewGuid(), sucursal, dispositivo);
    Verificar(otraEmpresa.Leer().Count == 0, "Se expusieron pedidos de otra empresa");
    using (var ajena = new SincronizadorPedidos(otraEmpresa, raiz, clave))
    {
        try { await ajena.SincronizarAsync(); throw new Exception("Faltó rechazar el origen"); }
        catch (InvalidDataException) { }
    }
    var detalleInicial = ResumenPedidoQr.Desde(local.Leer().Single(x => x.Id == a));
    Verificar(detalleInicial.PuedeDecidir && detalleInicial.Coincide(detalleInicial.Numero.ToLowerInvariant()) &&
        detalleInicial.Coincide($"Mesa {detalleInicial.MesaNumero:00}") &&
        detalleInicial.Total == detalleInicial.Lineas.Sum(x => x.Subtotal), "Detalle de caja");
    Verificar(!ResumenPedidoQr.Desde(local.Leer().Single(x => x.Id == a) with { PuedeDecidir = false }).PuedeDecidir,
        "Acciones visibles en modo lectura");
    local.Encolar(a, true);
    local.Encolar(b, false, "Sin stock");
    using (var caido = new SincronizadorPedidos(local, new Uri("http://127.0.0.1:1/"), clave))
    {
        try { await caido.SincronizarAsync(); throw new Exception("Se esperaba desconexión"); }
        catch (HttpRequestException) { }
    }

    // Caja A ya recibió confirmación en MySQL pero se perdió la respuesta.
    // En B otra caja decidió lo contrario antes de recuperar la conexión.
    await Caja($"api/v1/pos/pedidos/{a}/decision", '1', new { aceptar = true });
    await Caja($"api/v1/pos/pedidos/{b}/decision", '4', new { aceptar = true });
    var reabierta = new BandejaQrLocal(ruta, empresa, sucursal, dispositivo);
    Verificar(reabierta.Leer().Count(x => x.ResultadoDecision == "pendiente") == 2, "Cola perdida");
    var cola = reabierta.Leer().Select(ResumenPedidoQr.Desde).ToList();
    Verificar(cola.Single(x => x.Id == a) is { AceptarLocal: true, PuedeDecidir: false } &&
        cola.Single(x => x.Id == b) is { AceptarLocal: false, PuedeDecidir: false }, "Acciones duplicadas");
    using var reinicio = new SincronizadorPedidos(reabierta, raiz, clave);
    await reinicio.SincronizarAsync();
    var tercero = await Crear();
    await reinicio.SincronizarAsync();
    reabierta.Encolar(tercero, false, "Cocina cerrada");
    await reinicio.SincronizarAsync();
    await reinicio.SincronizarAsync();
    var filas = reabierta.Leer();
    Verificar(filas.Count == 6 && filas.All(x => x.Version == 2), "Duplicado o versión incorrecta");
    Verificar(filas.Single(x => x.Id == a) is { Estado: "Aceptado", ResultadoDecision: "confirmada" }, "Reintento");
    Verificar(filas.Single(x => x.Id == b) is { Estado: "Aceptado", ResultadoDecision: "conflicto" }, "Conflicto");
    Verificar(filas.Single(x => x.Id == tercero) is { Estado: "Rechazado", ResultadoDecision: "confirmada" }, "Rechazo");
    Verificar((await Caja(eventos, '1')).GetProperty("eventos").GetArrayLength() == 0, "Pendientes");
    var vista = filas.Select(ResumenPedidoQr.Desde).ToList();
    Verificar(vista.All(x => !x.PuedeDecidir) && vista.Single(x => x.Id == b).Situacion.Contains("Conflicto")
        && vista.Single(x => x.Id == tercero).MotivoRechazo == "Cocina cerrada", "Estado final de caja");
    Console.WriteLine("OK sincronización: 6 pedidos, 12 versiones, desconexión, reapertura, conflicto y reintento.");
}
finally { File.Delete(ruta); }
