using Microsoft.EntityFrameworkCore;

namespace SisRestaurant.Api.Endpoints;

public static partial class PosEndpoints
{
    private sealed record Aviso(Guid Id, Guid PedidoId, long VersionPedido);
    private sealed record SecuenciaEvento(long Secuencia);

    private static void MapEventos(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/eventos", (HttpContext http, Datos.CentralDbContext db) =>
            Ejecutar(http, db, async (contexto, a, ct) =>
            {
                if (!a.VerPedidos) return Results.StatusCode(403);
                // No usar MAX(Secuencia) como cursor. Dos transacciones pueden confirmar en orden inverso.
                var eventos = await contexto.Database.SqlQuery<Aviso>($"""
                    SELECT e.Id,e.PedidoId,e.VersionPedido
                    FROM EventoSincronizacion e
                    JOIN Pedido p ON p.EmpresaId=e.EmpresaId AND p.SucursalId=e.SucursalId AND p.Id=e.PedidoId
                    WHERE e.EmpresaId={a.EmpresaId} AND e.SucursalId={a.SucursalId} AND p.Origen='QR'
                      AND NOT EXISTS (
                        SELECT 1 FROM RecepcionEventoPos r WHERE r.EmpresaId=e.EmpresaId
                          AND r.SucursalId=e.SucursalId AND r.DispositivoId={a.DispositivoId}
                          AND r.Secuencia=e.Secuencia)
                    ORDER BY e.Secuencia LIMIT 25
                    """).ToListAsync(ct);
                return Results.Ok(new { a.EmpresaId, a.SucursalId, a.DispositivoId, a.DecidirPedidos, eventos });
            }));

        grupo.MapPost("/eventos/{id:guid}/confirmar", (Guid id, HttpContext http, Datos.CentralDbContext db) =>
            Ejecutar(http, db, async (contexto, a, ct) =>
            {
                if (!a.VerPedidos) return Results.StatusCode(403);
                var filas = await contexto.Database.SqlQuery<SecuenciaEvento>($"""
                    SELECT e.Secuencia FROM EventoSincronizacion e
                    JOIN Pedido p ON p.EmpresaId=e.EmpresaId AND p.SucursalId=e.SucursalId AND p.Id=e.PedidoId
                    WHERE e.EmpresaId={a.EmpresaId} AND e.SucursalId={a.SucursalId}
                      AND e.Id={id} AND p.Origen='QR'
                    """).ToListAsync(ct);
                if (filas.SingleOrDefault() is not { } aviso) return Results.NotFound();
                await contexto.Database.ExecuteSqlAsync($"""
                    INSERT INTO RecepcionEventoPos(EmpresaId,SucursalId,DispositivoId,Secuencia)
                    VALUES({a.EmpresaId},{a.SucursalId},{a.DispositivoId},{aviso.Secuencia})
                    ON DUPLICATE KEY UPDATE Secuencia=Secuencia
                    """, ct);
                return Results.NoContent();
            }));
    }
}
