using System.Text.Json;

namespace PosCafeteria.Infraestructura.Servicios;

public sealed record LineaPedidoQr(string Nombre, int Cantidad, decimal PrecioUnitario,
    decimal Subtotal, string? Observacion);

public sealed record ResumenPedidoQr(Guid Id, string Numero, int MesaNumero, string Salon,
    DateTimeOffset RegistradoUtc, string Moneda, decimal Total, string Estado, string EstadoPago,
    string? Comentario, string? MotivoRechazo, LineaPedidoQr[] Lineas)
{
    public string? Resultado { get; private init; }
    public bool? AceptarLocal { get; private init; }
    public bool Autorizado { get; private init; }
    public bool Pendiente => Estado == "Enviado" && Resultado is null;
    public bool PuedeDecidir => Autorizado && Pendiente && EstadoPago == "PendienteEnCaja";
    public string Ubicacion => $"Mesa {MesaNumero:00} · {Salon}";
    public string Fecha => RegistradoUtc.LocalDateTime.ToString("dd/MM HH:mm");
    public string Importe => $"{(Moneda == "PEN" ? "S/" : Moneda)} {Total:N2}";
    public string Situacion => Resultado switch
    {
        "pendiente" => AceptarLocal == true ? "Aceptación en cola" : "Rechazo en cola",
        "conflicto" => $"Conflicto · {Estado}",
        _ => Pendiente ? "Por atender" : Estado
    };
    public string Pago => EstadoPago == "PendienteEnCaja" ? "Pago pendiente en caja" : EstadoPago;
    public bool Coincide(string filtro) => Numero.Contains(filtro, StringComparison.OrdinalIgnoreCase)
        || Ubicacion.Contains(filtro, StringComparison.OrdinalIgnoreCase);

    public static ResumenPedidoQr Desde(PedidoLocalQr fila)
    {
        var pedido = JsonSerializer.Deserialize<ResumenPedidoQr>(fila.Datos, JsonSerializerOptions.Web);
        if (pedido is null || pedido.Id != fila.Id || pedido.Estado != fila.Estado ||
            string.IsNullOrWhiteSpace(pedido.Numero) || pedido.Lineas is not { Length: > 0 } ||
            pedido.Lineas.Any(l => l is null || string.IsNullOrWhiteSpace(l.Nombre)))
            throw new InvalidDataException("El detalle del pedido está incompleto.");
        return pedido with { Resultado = fila.ResultadoDecision, AceptarLocal = fila.AceptarLocal,
            Autorizado = fila.PuedeDecidir };
    }
}
