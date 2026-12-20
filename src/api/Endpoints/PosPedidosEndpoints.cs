using Microsoft.EntityFrameworkCore;
using SisRestaurant.Api.Datos;

namespace SisRestaurant.Api.Endpoints;

public static partial class PosEndpoints
{
    public sealed record DecisionPedido(bool? Aceptar, string? Motivo);
    private sealed record Actual(string Estado, string EstadoPago, long VersionPedido);
    private sealed record DecisionPrevia(string Estado, string? Motivo);
    private sealed record FilaPedido(Guid Id, string Numero, Guid SesionMesaId, Guid MesaId,
        int MesaNumero, Guid SalonId, string Salon, DateTime CreadoUtc, string Moneda, decimal Total,
        string MedioPago, string Estado, string EstadoPago, long VersionPedido, string? Comentario,
        string? MotivoRechazo, Guid ProductoId, string Nombre, int Cantidad, decimal PrecioUnitario,
        decimal Subtotal, string Observacion);

    private static void MapBandeja(RouteGroupBuilder grupo)
    {
        MapEventos(grupo);
        grupo.MapGet("/pedidos", (HttpContext http, CentralDbContext db, Guid? mesaId,
            string? numero, bool? pendientes, int? pagina, int? limite) =>
            Ejecutar(http, db, async (contexto, a, ct) =>
            {
                if (!a.VerPedidos) return Results.StatusCode(403);
                var tamano = limite ?? 50;
                var indice = pagina ?? 1;
                if (tamano is < 1 or > 100 || indice < 1 || indice > int.MaxValue / tamano ||
                    numero is { Length: > 32 } || mesaId == Guid.Empty)
                    return Results.BadRequest(new { codigo = "filtro_invalido" });
                return Results.Ok(await Buscar(contexto, a, ct, mesaId: mesaId, numero: numero?.Trim(),
                    pendientes: pendientes == true, limite: tamano, offset: (indice - 1) * tamano));
            }));

        grupo.MapGet("/pedidos/{id:guid}", (Guid id, HttpContext http, CentralDbContext db) =>
            Ejecutar(http, db, async (contexto, a, ct) =>
            {
                if (!a.VerPedidos) return Results.StatusCode(403);
                var pedido = (await Buscar(contexto, a, ct, id)).SingleOrDefault();
                return pedido is null ? Results.NotFound() : Results.Ok(pedido);
            }));

        grupo.MapPost("/pedidos/{id:guid}/decision", (Guid id, DecisionPedido decision,
            HttpContext http, CentralDbContext db) =>
            Ejecutar(http, db, (contexto, a, ct) => Decidir(contexto, a, id, decision, ct)));
    }

    // Paginar pedidos antes de unir el detalle para que una página nunca corte las líneas.
    private static async Task<List<object>> Buscar(CentralDbContext db, Acceso a, CancellationToken ct,
        Guid? id = null, Guid? mesaId = null, string? numero = null, bool pendientes = false,
        int limite = 1, int offset = 0)
    {
        var filas = await db.Database.SqlQuery<FilaPedido>($"""
            SELECT p.Id,p.Numero,p.SesionMesaId,p.MesaId,m.Numero AS MesaNumero,m.SalonId,l.Nombre AS Salon,
                   p.CreadoUtc,p.Moneda,p.Total,p.PreferenciaPago AS MedioPago,p.Estado,p.EstadoPago,
                   p.VersionPedido,p.Comentario,h.Motivo AS MotivoRechazo,d.ProductoId,d.NombreProducto AS Nombre,
                   d.Cantidad,d.PrecioUnitario,d.Subtotal,d.Observacion
            FROM (
                SELECT x.*,sm.MesaId FROM Pedido x
                JOIN SesionMesa sm ON sm.EmpresaId=x.EmpresaId AND sm.SucursalId=x.SucursalId AND sm.Id=x.SesionMesaId
                WHERE x.EmpresaId={a.EmpresaId} AND x.SucursalId={a.SucursalId} AND x.Origen='QR'
                  AND ({id == null} OR x.Id={id.GetValueOrDefault()})
                  AND ({mesaId == null} OR sm.MesaId={mesaId.GetValueOrDefault()})
                  AND ({string.IsNullOrEmpty(numero)} OR x.Numero={numero ?? ""})
                  AND ({!pendientes} OR x.Estado='pendienteAceptacion')
                ORDER BY x.CreadoUtc DESC,x.Id DESC LIMIT {limite} OFFSET {offset}
            ) p
            JOIN Mesa m ON m.EmpresaId=p.EmpresaId AND m.SucursalId=p.SucursalId AND m.Id=p.MesaId
            JOIN Salon l ON l.EmpresaId=m.EmpresaId AND l.SucursalId=m.SucursalId AND l.Id=m.SalonId
            JOIN PedidoDetalle d ON d.EmpresaId=p.EmpresaId AND d.SucursalId=p.SucursalId AND d.PedidoId=p.Id
            LEFT JOIN PedidoEstadoHistorial h ON h.EmpresaId=p.EmpresaId AND h.SucursalId=p.SucursalId
                 AND h.PedidoId=p.Id AND h.VersionPedido=p.VersionPedido AND h.Estado='rechazado'
            ORDER BY p.CreadoUtc DESC,p.Id DESC,d.Linea
            """).ToListAsync(ct);

        return filas.GroupBy(f => f.Id).Select(grupo =>
        {
            var p = grupo.First();
            var estado = p.Estado == "pendienteAceptacion" ? "Enviado"
                : char.ToUpperInvariant(p.Estado[0]) + p.Estado[1..];
            return (object)new
            {
                p.Id, p.Numero, a.SucursalId, p.SesionMesaId, p.MesaId, p.MesaNumero, p.SalonId, p.Salon,
                registradoUtc = DateTime.SpecifyKind(p.CreadoUtc, DateTimeKind.Utc),
                p.Moneda, p.Total, p.MedioPago, estado, p.EstadoPago, p.VersionPedido,
                p.Comentario, p.MotivoRechazo,
                lineas = grupo.Select(x => new
                {
                    x.ProductoId, x.Nombre, x.Cantidad, x.PrecioUnitario, x.Subtotal, x.Observacion
                }).ToArray()
            };
        }).ToList();
    }

    private static async Task<IResult> Decidir(CentralDbContext db, Acceso a, Guid id,
        DecisionPedido solicitud, CancellationToken ct)
    {
        if (!a.VerPedidos || !a.DecidirPedidos) return Results.StatusCode(403);
        var motivo = solicitud.Motivo?.Trim();
        if (solicitud.Aceptar is not bool aceptar || motivo is { Length: > 200 } ||
            aceptar != string.IsNullOrEmpty(motivo))
            return Results.UnprocessableEntity(new { codigo = "decision_invalida" });
        if (aceptar) motivo = null;
        var estado = aceptar ? "aceptado" : "rechazado";
        var e = a.EmpresaId;
        var s = a.SucursalId;
        // Ejecutar mantiene la transacción hasta que se escriben historial y evento.
        var actual = (await db.Database.SqlQuery<Actual>($"""
            SELECT Estado,EstadoPago,VersionPedido FROM Pedido
            WHERE EmpresaId={e} AND SucursalId={s} AND Id={id} AND Origen='QR' FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();
        if (actual is null) return Results.NotFound();

        if (actual.Estado != "pendienteAceptacion")
        {
            // La decisión original sigue siendo válida si el pedido ya avanzó a cocina.
            var anterior = (await db.Database.SqlQuery<DecisionPrevia>($"""
                SELECT Estado,Motivo FROM PedidoEstadoHistorial
                WHERE EmpresaId={e} AND SucursalId={s} AND PedidoId={id}
                  AND Estado IN ('aceptado','rechazado') ORDER BY VersionPedido LIMIT 1
                """).ToListAsync(ct)).SingleOrDefault();
            if (anterior is null || anterior.Estado != estado || anterior.Motivo != motivo)
                return Results.Conflict(new { codigo = "ya_resuelto" });
        }
        else
        {
            if (actual.EstadoPago != "PendienteEnCaja")
                return Results.Conflict(new { codigo = "pago_incompatible" });
            var version = actual.VersionPedido + 1;
            await db.Database.ExecuteSqlAsync($"""
                UPDATE Pedido SET Estado={estado},VersionPedido={version}
                WHERE EmpresaId={e} AND SucursalId={s} AND Id={id}
                """, ct);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO PedidoEstadoHistorial(EmpresaId,SucursalId,PedidoId,VersionPedido,Estado,ActorId,Motivo)
                VALUES({e},{s},{id},{version},{estado},{a.DispositivoId},{motivo})
                """, ct);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO EventoSincronizacion(EmpresaId,SucursalId,Id,PedidoId,VersionPedido)
                VALUES({e},{s},{Guid.NewGuid()},{id},{version})
                """, ct);
        }
        return Results.Ok((await Buscar(db, a, ct, id)).Single());
    }
}
