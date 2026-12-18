using System.Data;
using Microsoft.EntityFrameworkCore;
using SisRestaurant.Api.Datos;
using SisRestaurant.Api.Mesas;

namespace SisRestaurant.Api.Endpoints;

public static partial class PosEndpoints
{
    private sealed record Acceso(Guid EmpresaId, Guid SucursalId, Guid DispositivoId,
        bool GestionMesas, bool GestionQr, bool VerPedidos, bool DecidirPedidos);
    private sealed record Salon(Guid Id, Guid SucursalId, string Nombre, bool Activo);
    private sealed record Mesa(Guid Id, Guid SucursalId, Guid SalonId, int Numero, int Capacidad,
        bool Activa, bool SalonActivo, Guid? SesionMesaId, Guid? QrId);
    private sealed record IdFila(Guid Id);

    public static void MapPosEndpoints(this WebApplication app)
    {
        var grupo = app.MapGroup("/api/v1/pos").WithTags("POS por sucursal");
        grupo.MapGet("/salones", (HttpContext http, CentralDbContext db) =>
            Ejecutar(http, db, Salones));
        grupo.MapGet("/mesas", (HttpContext http, CentralDbContext db) =>
            Ejecutar(http, db, Mesas));

        if (app.Configuration.GetValue<bool>("Pedidos:Habilitados"))
            MapBandeja(grupo);

        var mesas = grupo.MapGroup("/mesas/{mesaId:guid}");
        mesas.MapPost("/abrir", (Guid mesaId, HttpContext http, CentralDbContext db) =>
            Cambiar(http, db, mesaId, "abrir"));
        mesas.MapPost("/cerrar/{sesionId:guid}", (Guid mesaId, Guid sesionId, HttpContext http, CentralDbContext db) =>
            Cambiar(http, db, mesaId, "cerrar", sesionId));
        mesas.MapPost("/qr", (Guid mesaId, HttpContext http, CentralDbContext db) =>
            Cambiar(http, db, mesaId, "emitir"));
        mesas.MapPost("/qr/{qrId:guid}/reemplazar", (Guid mesaId, Guid qrId, HttpContext http, CentralDbContext db) =>
            Cambiar(http, db, mesaId, "reemplazar", qrId));
        mesas.MapDelete("/qr/{qrId:guid}", (Guid mesaId, Guid qrId, HttpContext http, CentralDbContext db) =>
            Cambiar(http, db, mesaId, "revocar", qrId));
    }

    private static async Task<IResult> Ejecutar(HttpContext http, CentralDbContext db,
        Func<CentralDbContext, Acceso, CancellationToken, Task<IResult>> operacion)
    {
        http.Response.Headers.CacheControl = "no-store";
        var cabecera = http.Request.Headers.Authorization.ToString();
        if (!cabecera.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !TokenMesa.EsValido(cabecera[7..])) return Results.Unauthorized();

        var ct = http.RequestAborted;
        var huella = TokenMesa.CalcularHash(cabecera[7..]);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var accesos = await db.Database.SqlQuery<Acceso>($"""
            SELECT a.EmpresaId,a.SucursalId,a.DispositivoId,a.GestionMesas,a.GestionQr,a.VerPedidos,a.DecidirPedidos
            FROM AccesoPos a
            JOIN Dispositivo d ON d.EmpresaId=a.EmpresaId AND d.SucursalId=a.SucursalId AND d.Id=a.DispositivoId
            JOIN Sucursal s ON s.EmpresaId=a.EmpresaId AND s.Id=a.SucursalId
            JOIN Empresa e ON e.Id=s.EmpresaId
            WHERE a.Huella={huella} AND a.RevocadoUtc IS NULL AND a.VenceUtc>UTC_TIMESTAMP(6)
              AND d.Activo AND s.Activa AND e.Activa FOR SHARE
            """).ToListAsync(ct);
        if (accesos.SingleOrDefault() is not { } acceso) return Results.Unauthorized();

        var resultado = await operacion(db, acceso, ct);
        if (resultado is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
            await tx.CommitAsync(ct);
        return resultado;
    }

    private static async Task<IResult> Salones(CentralDbContext db, Acceso a, CancellationToken ct)
    {
        var filas = await db.Database.SqlQuery<Salon>($"""
            SELECT Id,SucursalId,Nombre,Activo FROM Salon
            WHERE EmpresaId={a.EmpresaId} AND SucursalId={a.SucursalId} ORDER BY Nombre,Id
            """).ToListAsync(ct);
        return Results.Ok(filas.Select(x => new { x.Id, restauranteId = x.SucursalId, x.SucursalId, x.Nombre, x.Activo }));
    }

    private static async Task<IResult> Mesas(CentralDbContext db, Acceso a, CancellationToken ct)
    {
        var filas = await db.Database.SqlQuery<Mesa>($"""
            SELECT m.Id,m.SucursalId,m.SalonId,m.Numero,m.Capacidad,m.Activa,l.Activo AS SalonActivo,
                   sm.Id AS SesionMesaId,q.Id AS QrId
            FROM Mesa m
            JOIN Salon l ON l.EmpresaId=m.EmpresaId AND l.SucursalId=m.SucursalId AND l.Id=m.SalonId
            LEFT JOIN SesionMesa sm ON sm.EmpresaId=m.EmpresaId AND sm.SucursalId=m.SucursalId
                 AND sm.MesaId=m.Id AND sm.CierreUtc IS NULL
            LEFT JOIN MesaQr q ON q.EmpresaId=m.EmpresaId AND q.SucursalId=m.SucursalId
                 AND q.MesaId=m.Id AND q.RevocadoUtc IS NULL
            WHERE m.EmpresaId={a.EmpresaId} AND m.SucursalId={a.SucursalId}
            ORDER BY m.SalonId,m.Numero
            """).ToListAsync(ct);
        return Results.Ok(filas.Select(m => new
        {
            m.Id, restauranteId = m.SucursalId, m.SucursalId, m.SalonId, m.Numero, m.Capacidad,
            activo = m.Activa && m.SalonActivo, m.SesionMesaId, m.QrId
        }));
    }

    private static Task<IResult> Cambiar(HttpContext http, CentralDbContext db, Guid mesaId,
        string accion, Guid? esperado = null) =>
        Ejecutar(http, db, async (contexto, acceso, ct) =>
        {
            var sesion = accion is "abrir" or "cerrar";
            if (sesion ? !acceso.GestionMesas : !acceso.GestionQr)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var e = acceso.EmpresaId;
            var s = acceso.SucursalId;
            // Bloquear la mesa antes de leer la versión vigente. Una segunda caja debe
            // volver a leer el estado tras la confirmación de la primera.
            var mesas = await contexto.Database.SqlQuery<EstadoMesa>($"""
                SELECT m.Activa,l.Activo AS SalonActivo FROM Mesa m
                JOIN Salon l ON l.EmpresaId=m.EmpresaId AND l.SucursalId=m.SucursalId AND l.Id=m.SalonId
                WHERE m.EmpresaId={e} AND m.SucursalId={s} AND m.Id={mesaId}
                FOR UPDATE OF m FOR SHARE OF l
                """).ToListAsync(ct);
            if (mesas.SingleOrDefault() is not { } mesa) return Results.NotFound();
            if ((!mesa.Activa || !mesa.SalonActivo) && accion is not ("cerrar" or "revocar"))
                return Results.Conflict(new { codigo = "mesa_inactiva" });

            var id = Guid.NewGuid();
            string? token = null;
            if (sesion)
            {
                var abierta = (await contexto.Database.SqlQuery<IdFila>($"""
                    SELECT Id FROM SesionMesa WHERE EmpresaId={e} AND SucursalId={s}
                      AND MesaId={mesaId} AND CierreUtc IS NULL FOR UPDATE
                    """).ToListAsync(ct)).SingleOrDefault();
                if (accion == "abrir")
                {
                    if (abierta is not null) return Results.Ok(new { sesionMesaId = abierta.Id });
                    await contexto.Database.ExecuteSqlAsync($"""
                        INSERT INTO SesionMesa(EmpresaId,SucursalId,Id,MesaId) VALUES ({e},{s},{id},{mesaId})
                        """, ct);
                }
                else
                {
                    if (abierta is null || abierta.Id != esperado)
                        return Results.Conflict(new { codigo = "sesion_cambiada" });
                    id = abierta.Id;
                    var pendientes = await contexto.Database.SqlQuery<IdFila>($"""
                        SELECT Id FROM Pedido WHERE EmpresaId={e} AND SucursalId={s} AND SesionMesaId={id}
                          AND Estado NOT IN ('rechazado','cancelado')
                          AND (Estado NOT IN ('entregado','finalizado') OR EstadoPago<>'Pagado')
                        LIMIT 1 FOR UPDATE
                        """).ToListAsync(ct);
                    if (pendientes.Count != 0) return Results.Conflict(new { codigo = "pedidos_pendientes" });
                    await contexto.Database.ExecuteSqlAsync($"""
                        UPDATE SesionMesa SET CierreUtc=UTC_TIMESTAMP(6)
                        WHERE EmpresaId={e} AND SucursalId={s} AND Id={id}
                        """, ct);
                }
            }
            else
            {
                var actual = (await contexto.Database.SqlQuery<IdFila>($"""
                    SELECT Id FROM MesaQr WHERE EmpresaId={e} AND SucursalId={s}
                      AND MesaId={mesaId} AND RevocadoUtc IS NULL FOR UPDATE
                    """).ToListAsync(ct)).SingleOrDefault();
                if (actual?.Id != esperado) return Results.Conflict(new { codigo = "qr_cambiado" });
                if (actual is not null)
                {
                    await contexto.Database.ExecuteSqlAsync($"""
                        UPDATE MesaQr SET RevocadoUtc=UTC_TIMESTAMP(6)
                        WHERE EmpresaId={e} AND SucursalId={s} AND Id={actual.Id}
                        """, ct);
                    if (accion == "revocar") id = actual.Id;
                }
                if (accion != "revocar")
                {
                    token = TokenMesa.Generar();
                    await contexto.Database.ExecuteSqlAsync($"""
                        INSERT INTO MesaQr(EmpresaId,SucursalId,Id,MesaId,TokenHash)
                        VALUES({e},{s},{id},{mesaId},{TokenMesa.CalcularHash(token)})
                        """, ct);
                }
            }

            await contexto.Database.ExecuteSqlAsync($"""
                INSERT INTO HistorialMesaPos(EmpresaId,SucursalId,DispositivoId,MesaId,Accion,ReferenciaId)
                VALUES({e},{s},{acceso.DispositivoId},{mesaId},{accion},{id})
                """, ct);
            if (accion is "cerrar" or "revocar") return Results.NoContent();
            if (sesion) return Results.Ok(new { sesionMesaId = id });
            return Results.Ok(new { qrId = id, token });
        });

    private sealed record EstadoMesa(bool Activa, bool SalonActivo);
}
