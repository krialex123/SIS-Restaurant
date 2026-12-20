using Microsoft.EntityFrameworkCore;
using SisRestaurant.Api.Datos;
using SisRestaurant.Api.Mesas;

namespace SisRestaurant.Api.Endpoints;

public static class MesaEndpoints
{
    public sealed record SolicitudQr(string? Token);

    public static void MapMesaEndpoints(this WebApplication app)
    {
        var grupo = app.MapGroup("/api/v1/public").WithTags("Carta por mesa")
            .RequireRateLimiting(LimitesPublicos.Carta);
        grupo.MapPost("/mesa/validar", (SolicitudQr qr, CentralDbContext db, HttpContext http) =>
            ConsultarAsync(qr, db, http, incluirCarta: false));
        grupo.MapPost("/carta/mesa", (SolicitudQr qr, CentralDbContext db, HttpContext http) =>
            ConsultarAsync(qr, db, http, incluirCarta: true));
    }

    private static async Task<IResult> ConsultarAsync(SolicitudQr qr, CentralDbContext db,
        HttpContext http, bool incluirCarta)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!TokenMesa.EsValido(qr.Token))
            return Results.BadRequest(new { codigo = "qr_invalido" });

        var ct = http.RequestAborted;
        var hash = TokenMesa.CalcularHash(qr.Token!);
        // Una sola instantánea para el estado del QR, la versión y los precios.
        await using var lectura = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, ct);
        var mesas = await db.Database.SqlQuery<MesaPublica>($"""
            SELECT q.EmpresaId, q.SucursalId, s.Nombre AS Sede, q.MesaId,
                   m.SalonId, l.Nombre AS Salon, m.Numero, s.Moneda, s.VersionCarta, q.RevocadoUtc
            FROM MesaQr q
            JOIN Mesa m ON m.EmpresaId=q.EmpresaId AND m.SucursalId=q.SucursalId AND m.Id=q.MesaId
            JOIN Salon l ON l.EmpresaId=m.EmpresaId AND l.SucursalId=m.SucursalId AND l.Id=m.SalonId
            JOIN Sucursal s ON s.EmpresaId=q.EmpresaId AND s.Id=q.SucursalId
            JOIN Empresa e ON e.Id=q.EmpresaId
            WHERE q.TokenHash={hash} AND m.Activa AND l.Activo AND s.Activa AND e.Activa
            """).ToListAsync(ct);
        var mesa = mesas.SingleOrDefault();
        if (mesa is null)
            return Results.NotFound(new { codigo = "qr_invalido" });
        if (mesa.RevocadoUtc is not null)
            return Results.Json(new { codigo = "qr_revocado" }, statusCode: StatusCodes.Status410Gone);

        if (!incluirCarta)
            return Results.Ok(new
            {
                qr.Token, mesa.SucursalId, mesa.Sede, mesa.MesaId, mesa.SalonId, mesa.Salon, mesa.Numero,
                // Límite de visualización para la web. No autoriza pedidos ni pagos.
                venceUtc = DateTimeOffset.UtcNow.AddHours(2)
            });

        var filas = await db.LeerCartaAsync(mesa.EmpresaId, mesa.SucursalId, ct);
        await lectura.CommitAsync(ct);
        return Results.Ok(new
        {
            mesa.SucursalId, version = mesa.VersionCarta, mesa.Moneda,
            restauranteDisponible = true,
            categorias = filas.Select(x => new { id = x.CategoriaId, nombre = x.Categoria }).Distinct(),
            productos = filas.Select(x => new
            {
                id = x.ProductoId, x.CategoriaId, x.Nombre, x.Descripcion, x.ImagenUrl,
                x.Precio, x.Disponible, publicado = true
            })
        });
    }

    private sealed class MesaPublica
    {
        public Guid EmpresaId { get; init; }
        public Guid SucursalId { get; init; }
        public Guid MesaId { get; init; }
        public Guid SalonId { get; init; }
        public required string Sede { get; init; }
        public required string Salon { get; init; }
        public int Numero { get; init; }
        public required string Moneda { get; init; }
        public long VersionCarta { get; init; }
        public DateTime? RevocadoUtc { get; init; }
    }
}
