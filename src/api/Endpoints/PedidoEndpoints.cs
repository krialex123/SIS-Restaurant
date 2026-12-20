using Microsoft.AspNetCore.DataProtection;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SisRestaurant.Api.Datos;
using SisRestaurant.Api.Mesas;

namespace SisRestaurant.Api.Endpoints;

public static class PedidoEndpoints
{
    public sealed record Linea(Guid ProductoId, int Cantidad, string? Observacion);
    public sealed record Solicitud(Guid SesionMesaId, Guid SesionComensalId, long VersionCarta,
        string MedioPago, string? Comentario, Linea[] Lineas);

    public static void MapPedidoEndpoints(this WebApplication app)
    {
        var grupo = app.MapGroup("/api/v1/public").WithTags("Pedidos de mesa");
        grupo.MapPost("/mesa/sesion", Iniciar).RequireRateLimiting(LimitesPublicos.Sesiones);
        grupo.MapPost("/pedidos", Registrar).RequireRateLimiting(LimitesPublicos.Envios);
        grupo.MapGet("/pedidos", Listar).RequireRateLimiting(LimitesPublicos.Consultas);
        grupo.MapGet("/pedidos/{id:guid}", Consultar).RequireRateLimiting(LimitesPublicos.Consultas);
    }

    public sealed record Apertura(string? Token, Guid? ComensalAnterior = null);

    private static async Task<IResult> Iniciar(Apertura qr, CentralDbContext db, IDataProtectionProvider proteccion,
        HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!TokenMesa.EsValido(qr.Token)) return Results.BadRequest(new { codigo = "qr_invalido" });
        var hash = TokenMesa.CalcularHash(qr.Token!);
        var token = TokenMesa.Generar();
        var id = Guid.NewGuid();
        var vence = DateTime.UtcNow.AddHours(2);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var mesas = await db.Database.SqlQuery<MesaAbierta>($"""
            SELECT q.EmpresaId, q.SucursalId, q.Id AS QrId, q.RevocadoUtc, sm.Id AS SesionMesaId
            FROM MesaQr q
            LEFT JOIN SesionMesa sm ON sm.EmpresaId=q.EmpresaId AND sm.SucursalId=q.SucursalId AND sm.MesaId=q.MesaId
                 AND sm.CierreUtc IS NULL AND sm.InicioUtc<=UTC_TIMESTAMP(6)
            JOIN Mesa m ON m.EmpresaId=q.EmpresaId AND m.SucursalId=q.SucursalId AND m.Id=q.MesaId
            JOIN Salon l ON l.EmpresaId=m.EmpresaId AND l.SucursalId=m.SucursalId AND l.Id=m.SalonId
            JOIN Sucursal s ON s.EmpresaId=q.EmpresaId AND s.Id=q.SucursalId
            JOIN Empresa e ON e.Id=s.EmpresaId
            WHERE q.TokenHash={hash} AND m.Activa AND l.Activo AND s.Activa AND e.Activa
            """).ToListAsync(ct);
        var mesa = mesas.SingleOrDefault();
        if (mesa is null) return Results.NotFound(new { codigo = "qr_invalido" });
        if (mesa.RevocadoUtc is not null)
            return Results.Json(new { codigo = "qr_revocado" }, statusCode: StatusCodes.Status410Gone);
        if (mesa.SesionMesaId is not Guid sesionMesaId)
            return Results.Json(new { codigo = "mesa_no_habilitada" }, statusCode: StatusCodes.Status403Forbidden);
        // Solo la carta servida en el mismo origen HTTPS puede solicitar la recuperación.
        var navegador = http.Request.IsHttps && http.Request.Headers["Sec-Fetch-Site"] == "same-origin";
        var protector = proteccion.CreateProtector("SisRestaurant.Comensal.v1", mesa.QrId.ToString("N"), sesionMesaId.ToString("N"));
        if (navegador && qr.ComensalAnterior is Guid anterior &&
            http.Request.Cookies.TryGetValue(NombreCookie(anterior), out var valor) &&
            LeerCredencial(protector, valor) is string previa)
        {
            var huella = TokenMesa.CalcularHash(previa);
            var vigencias = await db.Database.SqlQuery<DateTime>($"""
                SELECT VenceUtc AS Value FROM SesionComensal
                WHERE EmpresaId={mesa.EmpresaId} AND SucursalId={mesa.SucursalId}
                  AND Id={anterior} AND SesionMesaId={sesionMesaId} AND MesaQrId={mesa.QrId}
                  AND TokenHash={huella} AND RevocadaUtc IS NULL AND VenceUtc>UTC_TIMESTAMP(6)
                """).ToListAsync(ct);
            if (vigencias.Count == 1)
            {
                await tx.CommitAsync(ct);
                return Results.Ok(new { sesionMesaId, sesionComensalId = anterior, token = previa,
                    venceUtc = DateTime.SpecifyKind(vigencias[0], DateTimeKind.Utc) });
            }
        }

        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO SesionComensal(EmpresaId,SucursalId,Id,SesionMesaId,MesaQrId,TokenHash,VenceUtc)
            VALUES({mesa.EmpresaId},{mesa.SucursalId},{id},{sesionMesaId},{mesa.QrId},
                   {TokenMesa.CalcularHash(token)},{vence})
            """, ct);
        await tx.CommitAsync(ct);
        if (navegador)
        {
            http.Response.Cookies.Append(NombreCookie(id), protector.Protect(token), new CookieOptions
            {
                HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = vence
            });
        }
        return Results.Ok(new { sesionMesaId, sesionComensalId = id, token, venceUtc = vence });
    }

    private static string NombreCookie(Guid id) => $"__Host-sis-{id:N}";

    private static string? LeerCredencial(IDataProtector protector, string valor)
    {
        try
        {
            var token = protector.Unprotect(valor);
            return TokenMesa.EsValido(token) ? token : null;
        }
        catch (CryptographicException)
        {
            // Cookie alterada, de otra atención o protegida con claves que ya no están disponibles.
            return null;
        }
    }

    private static async Task<Sesion?> Autorizar(CentralDbContext db, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var auth = http.Request.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !TokenMesa.EsValido(auth[7..])) return null;

        var hash = TokenMesa.CalcularHash(auth[7..]);
        // Serializar confirmaciones de la misma sesión antes de consultar la clave de reintento.
        var filas = await db.Database.SqlQuery<Sesion>($"""
            SELECT c.EmpresaId,c.SucursalId,c.Id AS ComensalId,c.SesionMesaId,
                   s.Nombre AS Sede,m.Numero AS MesaNumero,s.Moneda,s.VersionCarta
            FROM SesionComensal c
            JOIN SesionMesa sm ON sm.EmpresaId=c.EmpresaId AND sm.SucursalId=c.SucursalId AND sm.Id=c.SesionMesaId
            JOIN MesaQr q ON q.EmpresaId=c.EmpresaId AND q.SucursalId=c.SucursalId
                 AND q.Id=c.MesaQrId AND q.MesaId=sm.MesaId
            JOIN Mesa m ON m.EmpresaId=q.EmpresaId AND m.SucursalId=q.SucursalId AND m.Id=q.MesaId
            JOIN Salon l ON l.EmpresaId=m.EmpresaId AND l.SucursalId=m.SucursalId AND l.Id=m.SalonId
            JOIN Sucursal s ON s.EmpresaId=q.EmpresaId AND s.Id=q.SucursalId
            JOIN Empresa e ON e.Id=s.EmpresaId
            WHERE c.TokenHash={hash} AND c.RevocadaUtc IS NULL AND c.VenceUtc>UTC_TIMESTAMP(6)
              AND sm.CierreUtc IS NULL AND q.RevocadoUtc IS NULL AND m.Activa AND l.Activo AND s.Activa AND e.Activa
            FOR UPDATE OF c FOR SHARE OF sm,q,m,l,s,e
            """).ToListAsync(ct);
        return filas.SingleOrDefault();
    }

    private static bool Valida(Solicitud p) =>
        p.VersionCarta > 0 && p.MedioPago == "caja" && p.Comentario is not { Length: > 140 } &&
        p.Lineas is { Length: > 0 and <= 100 } &&
        p.Lineas.All(l => l is not null && l.ProductoId != Guid.Empty && l.Cantidad is >= 1 and <= 20 &&
                          l.Observacion is not { Length: > 140 }) &&
        p.Lineas.DistinctBy(l => (l.ProductoId, l.Observacion?.Trim() ?? "")).Count() == p.Lineas.Length;

    private static async Task<IResult> Registrar(Solicitud p, CentralDbContext db, HttpContext http,
        CancellationToken ct)
    {
        if (!Guid.TryParseExact(http.Request.Headers["Idempotency-Key"].ToString(), "D", out var clave)
            || clave == Guid.Empty || !Valida(p))
            return Results.UnprocessableEntity(new { codigo = "solicitud_invalida" });

        for (var intento = 0; ; intento++)
        {
            try
            {
                return await RegistrarEnTransaccion(p, clave, db, http, ct);
            }
            catch (MySql.Data.MySqlClient.MySqlException error) when (error.Number == 1213)
            {
                // InnoDB ya anuló la transacción completa. Repetir con la misma clave y autorización.
                if (intento >= 3)
                {
                    http.Response.Headers.RetryAfter = "1";
                    return Results.Json(new { codigo = "central_ocupada" }, statusCode: 503);
                }
                await Task.Delay(Random.Shared.Next(15, 50) << intento, ct);
            }
        }
    }

    private static async Task<IResult> RegistrarEnTransaccion(Solicitud p, Guid clave, CentralDbContext db,
        HttpContext http, CancellationToken ct)
    {
        // Autorizar bloquea la fila del comensal FOR UPDATE antes de la primera lectura consistente.
        // Dos envíos del mismo comensal se serializan. Al consultar una clave ausente no bloqueamos
        // el intervalo de inserción de otros comensales. La carta se lee en la misma instantánea.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var s = await Autorizar(db, http, ct);
        if (s is null || s.ComensalId != p.SesionComensalId || s.SesionMesaId != p.SesionMesaId)
            return Results.Unauthorized();

        var e = s.EmpresaId;
        var suc = s.SucursalId;
        var huella = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(p));
        var previas = await db.Database.SqlQuery<Previa>($"""
            SELECT PedidoId,Huella FROM SolicitudIdempotente
            WHERE EmpresaId={e} AND SucursalId={suc} AND SesionComensalId={s.ComensalId} AND Clave={clave}
            """).ToListAsync(ct);
        if (previas.SingleOrDefault() is { } previa)
        {
            if (!huella.SequenceEqual(previa.Huella))
                return Results.Conflict(new { codigo = "conflicto_idempotencia" });
            return Results.Ok(await Leer(db, s, previa.PedidoId, ct));
        }

        var carta = (await db.LeerCartaAsync(e, suc, ct)).ToDictionary(x => x.ProductoId);
        if (s.VersionCarta != p.VersionCarta ||
            p.Lineas.Any(l => !carta.TryGetValue(l.ProductoId, out var a) || !a.Disponible))
        {
            var cambios = p.Lineas.Select(l =>
            {
                var a = carta.GetValueOrDefault(l.ProductoId);
                return new { l.ProductoId, nombre = a?.Nombre ?? "", precioNuevo = a?.Precio,
                    disponible = a?.Disponible ?? false };
            });
            return Results.Conflict(new { codigo = "carta_cambiada", s.VersionCarta, cambios });
        }

        var total = p.Lineas.Sum(l => l.Cantidad * carta[l.ProductoId].Precio);
        if (total > 9999999999999999.99m) return Results.UnprocessableEntity();
        var id = Guid.NewGuid();
        var numero = "QR-" + id.ToString("N")[..12].ToUpperInvariant();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Pedido(EmpresaId,SucursalId,Id,SesionMesaId,SesionComensalId,Numero,Origen,
                               Estado,VersionCarta,Moneda,Total,Comentario)
            VALUES({e},{suc},{id},{s.SesionMesaId},{s.ComensalId},{numero},'QR',
                   'pendienteAceptacion',{s.VersionCarta},{s.Moneda},{total},{p.Comentario})
            """, ct);
        var linea = 0;
        foreach (var l in p.Lineas)
        {
            var a = carta[l.ProductoId];
            linea++;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO PedidoDetalle(EmpresaId,SucursalId,PedidoId,Linea,ProductoId,NombreProducto,
                                          Cantidad,PrecioUnitario,Observacion)
                VALUES({e},{suc},{id},{linea},{a.ProductoId},{a.Nombre},{l.Cantidad},{a.Precio},
                       {l.Observacion?.Trim() ?? ""})
                """, ct);
        }
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO PedidoEstadoHistorial(EmpresaId,SucursalId,PedidoId,VersionPedido,Estado,ActorId)
            VALUES({e},{suc},{id},1,'pendienteAceptacion',{s.ComensalId})
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO SolicitudIdempotente(EmpresaId,SucursalId,SesionComensalId,Clave,Huella,PedidoId)
            VALUES({e},{suc},{s.ComensalId},{clave},{huella},{id})
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO EventoSincronizacion(EmpresaId,SucursalId,Id,PedidoId,VersionPedido)
            VALUES({e},{suc},{Guid.NewGuid()},{id},1)
            """, ct);
        var pedido = await Leer(db, s, id, ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/v1/public/pedidos/{id}", pedido);
    }

    private static async Task<IResult> Consultar(Guid id, CentralDbContext db, HttpContext http,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var s = await Autorizar(db, http, ct);
        if (s is null) return Results.Unauthorized();
        var pedido = await Leer(db, s, id, ct);
        return pedido is null ? Results.NotFound() : Results.Ok(pedido);
    }

    private static async Task<IResult> Listar(CentralDbContext db, HttpContext http,
        int? pagina, int? limite, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var s = await Autorizar(db, http, ct);
        if (s is null) return Results.Unauthorized();

        var numero = pagina ?? 1;
        var tamano = limite ?? 50;
        if (tamano is < 1 or > 100 || numero < 1 || numero > int.MaxValue / tamano)
            return Results.BadRequest(new { codigo = "paginacion_invalida" });

        return Results.Ok(await Buscar(db, s, null, tamano, (numero - 1) * tamano, ct));
    }

    private static async Task<object?> Leer(CentralDbContext db, Sesion s, Guid id, CancellationToken ct)
        => (await Buscar(db, s, id, 1, 0, ct)).SingleOrDefault();

    // La identidad proviene exclusivamente del bearer validado. Paginar antes de unir las líneas.
    private static async Task<List<object>> Buscar(CentralDbContext db, Sesion s, Guid? id,
        int limite, int offset, CancellationToken ct)
    {
        var filas = await db.Database.SqlQuery<FilaPedido>($"""
            SELECT p.Id,p.Numero,p.CreadoUtc,p.Moneda,p.Total,p.PreferenciaPago AS MedioPago,
                   CASE WHEN p.Estado='pendienteAceptacion' THEN 'Enviado'
                        ELSE CONCAT(UPPER(LEFT(p.Estado,1)),SUBSTRING(p.Estado,2)) END AS Estado,
                   p.EstadoPago,p.Comentario,h.Motivo AS MotivoRechazo,
                   d.ProductoId,d.NombreProducto AS Nombre,d.Cantidad,d.PrecioUnitario,d.Observacion,d.Subtotal
            FROM (
                SELECT x.* FROM Pedido x
                WHERE x.EmpresaId={s.EmpresaId} AND x.SucursalId={s.SucursalId}
                  AND x.SesionComensalId={s.ComensalId} AND x.SesionMesaId={s.SesionMesaId}
                  AND ({id == null} OR x.Id={id.GetValueOrDefault()})
                ORDER BY x.CreadoUtc DESC,x.Id DESC LIMIT {limite} OFFSET {offset}
            ) p
            JOIN PedidoDetalle d ON d.EmpresaId=p.EmpresaId AND d.SucursalId=p.SucursalId AND d.PedidoId=p.Id
            LEFT JOIN PedidoEstadoHistorial h ON h.EmpresaId=p.EmpresaId AND h.SucursalId=p.SucursalId
                 AND h.PedidoId=p.Id AND h.VersionPedido=p.VersionPedido AND h.Estado='rechazado'
            ORDER BY p.CreadoUtc DESC,p.Id DESC,d.Linea
            """).ToListAsync(ct);

        return filas.GroupBy(f => f.Id).Select(grupo =>
        {
            var p = grupo.First();
            return (object)new
            {
                p.Id, p.Numero, s.SucursalId, s.Sede, s.MesaNumero,
                registradoUtc = DateTime.SpecifyKind(p.CreadoUtc, DateTimeKind.Utc),
                p.Moneda, p.Total, p.MedioPago, p.Estado, p.EstadoPago, p.MotivoRechazo, p.Comentario,
                lineas = grupo.Select(d => new
                {
                    d.ProductoId, d.Nombre, d.Cantidad, d.PrecioUnitario, d.Observacion, d.Subtotal
                }).ToList()
            };
        }).ToList();
    }

    private sealed record MesaAbierta(Guid EmpresaId, Guid SucursalId, Guid QrId, DateTime? RevocadoUtc, Guid? SesionMesaId);
    private sealed record Sesion(Guid EmpresaId, Guid SucursalId, Guid ComensalId, Guid SesionMesaId,
        string Sede, int MesaNumero, string Moneda, long VersionCarta);
    private sealed record Previa(Guid PedidoId, byte[] Huella);
    private sealed record FilaPedido(Guid Id, string Numero, DateTime CreadoUtc, string Moneda, decimal Total,
        string MedioPago, string Estado, string EstadoPago, string? Comentario, string? MotivoRechazo,
        Guid ProductoId, string Nombre, int Cantidad, decimal PrecioUnitario, string Observacion, decimal Subtotal);
}
