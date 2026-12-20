using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace PosCafeteria.Infraestructura.Servicios;

public sealed class SincronizadorPedidos : IDisposable
{
    private sealed record Evento(Guid Id, Guid PedidoId, long VersionPedido);
    private sealed record Lote(Guid EmpresaId, Guid SucursalId, Guid DispositivoId,
        bool DecidirPedidos, Evento[] Eventos);

    private readonly HttpClient _http;
    private readonly BandejaQrLocal _local;

    public SincronizadorPedidos(BandejaQrLocal local, Uri raiz, string token)
        : this(local, raiz, token, new HttpClientHandler { AllowAutoRedirect = false }) { }

    internal SincronizadorPedidos(BandejaQrLocal local, Uri raiz, string token, HttpMessageHandler handler)
    {
        if (!raiz.IsAbsoluteUri || !(raiz.Scheme == "https" || (raiz.Scheme == "http" && raiz.IsLoopback))
            || raiz.UserInfo != "" || raiz.Query != "" || raiz.Fragment != "")
            throw new ArgumentException("Usa la raíz HTTPS de la API o HTTP en loopback.");
        if (token.Length != 64 || !token.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new ArgumentException("Credencial de caja inválida.");
        _local = local;
        _http = new HttpClient(handler)
        {
            BaseAddress = new Uri(raiz.AbsoluteUri.TrimEnd('/') + "/api/v1/pos/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task SincronizarAsync(CancellationToken ct = default)
    {
        var lote = await _http.GetFromJsonAsync<Lote>("eventos", ct);
        if (lote?.Eventos is null || lote.EmpresaId != _local.EmpresaId ||
            lote.SucursalId != _local.SucursalId || lote.DispositivoId != _local.DispositivoId)
            throw new InvalidDataException("La API respondió para una caja distinta.");
        _local.Vincular(lote.DecidirPedidos);

        foreach (var d in _local.Pendientes())
        {
            using var respuesta = await _http.PostAsJsonAsync($"pedidos/{d.PedidoId}/decision",
                new { d.Aceptar, d.Motivo }, ct);
            if (respuesta.StatusCode == HttpStatusCode.Conflict)
            {
                var vigente = await Consultar(d.PedidoId, ct);
                _local.Guardar(d.PedidoId, 1, vigente, "conflicto");
                continue;
            }
            respuesta.EnsureSuccessStatusCode();
            var pedido = await respuesta.Content.ReadFromJsonAsync<JsonElement>(ct);
            _local.Guardar(d.PedidoId, 2, pedido, "confirmada");
        }

        // Una instantánea reciente cubre también eventos de versiones anteriores del mismo pedido.
        foreach (var grupo in lote.Eventos.GroupBy(e => e.PedidoId))
        {
            var pedido = await Consultar(grupo.Key, ct);
            _local.Guardar(grupo.Key, grupo.Max(e => e.VersionPedido), pedido);
            foreach (var evento in grupo)
            {
                using var acuse = await _http.PostAsync($"eventos/{evento.Id}/confirmar", null, ct);
                acuse.EnsureSuccessStatusCode();
            }
        }
    }

    private Task<JsonElement> Consultar(Guid id, CancellationToken ct) =>
        _http.GetFromJsonAsync<JsonElement>($"pedidos/{id}", ct);

    public async Task EjecutarAsync(Action<string> informar, CancellationToken ct)
    {
        var segundos = 5;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SincronizarAsync(ct);
                segundos = 5;
                informar("Consulta de pedidos completada.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
                IOException or InvalidDataException or JsonException or Microsoft.Data.Sqlite.SqliteException
                or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                segundos = Math.Min(segundos * 2, 60);
                var codigo = ex is HttpRequestException { StatusCode: { } status }
                    ? $"HTTP {(int)status}" : ex.GetType().Name;
                informar($"Sincronización pendiente ({codigo}). Reintento en {segundos} s.");
            }
            await Task.Delay(TimeSpan.FromSeconds(segundos), ct);
        }
    }

    public void Dispose() => _http.Dispose();
}
