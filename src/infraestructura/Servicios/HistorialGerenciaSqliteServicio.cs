using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

// Lectura de los detalles históricos no cubiertos por el contrato agregado IReporteServicio.
public sealed class HistorialGerenciaSqliteServicio : IHistorialGerenciaServicio
{
    private readonly string _ruta;
    private readonly AutenticacionServicio _auth;
    public HistorialGerenciaSqliteServicio(string ruta, AutenticacionServicio auth) { _ruta = ruta; _auth = auth; }
    private static DateTime Peru(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(-5);
    private static string Metodo(MetodoPago m) => m switch
    {
        MetodoPago.YapePlin => "Yape / Plin",
        MetodoPago.SinCobroAutorizado => "Sin cobro autorizado",
        _ => m.ToString()
    };
    private static ResultadoOperacion<HistorialGerenciaDto> Fallo(string codigo, string mensaje) =>
        ResultadoOperacion<HistorialGerenciaDto>.Fallo(codigo, mensaje);

    public async Task<ResultadoOperacion<HistorialGerenciaDto>> ConsultarAsync(SesionUsuarioDto sesion)
    {
        if (!_auth.SesionActiva(sesion) || sesion.Rol != "Administrador")
            return Fallo(CodigosErrorPos.NoAutorizado, "Gerencia requiere una sesión administrativa vigente.");
        try
        {
            // Mode=ReadOnly: incluso un error no puede crear otra base ni modificar registros.
            var cs = new SqliteConnectionStringBuilder { DataSource = _ruta, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5 };
            await using var conexion = new SqliteConnection(cs.ToString());
            await conexion.OpenAsync();
            // Una transacción diferida evita reservar un bloqueo de escritura en una conexión de lectura.
            await using var tx = conexion.BeginTransaction(deferred: true);
            var opts = new DbContextOptionsBuilder<CafeteriaDbContext>().UseSqlite(conexion).Options;
            await using var ctx = new CafeteriaDbContext(opts);
            await ctx.Database.UseTransactionAsync(tx);
            if (!await ctx.Usuarios.AsNoTracking().AnyAsync(u => u.Id == sesion.UsuarioId && u.Activo && u.Rol == RolUsuario.Administrador))
                return Fallo(CodigosErrorPos.NoAutorizado, "Usuario administrador no activo.");
            var ventas = await ctx.Ventas.AsNoTracking().Include(v => v.Detalles)
                .Where(v => v.Estado == EstadoVenta.Confirmada).ToListAsync();
            var pagos = (await ctx.Pagos.AsNoTracking().ToListAsync()).ToDictionary(x => x.VentaId);
            var comprobantes = (await ctx.Comprobantes.AsNoTracking().ToListAsync()).ToDictionary(x => x.VentaId);
            // No fabricar comprobantes ni importes para ventas antiguas incompletas.
            if (ventas.Any(v => !pagos.ContainsKey(v.Id) || !comprobantes.ContainsKey(v.Id)))
                return Fallo(CodigosErrorPos.EstadoInvalido, "Existen ventas confirmadas sin pago o comprobante. Revise la consistencia antes de emitir reportes.");
            var filas = ventas.Select(v =>
            {
                var pago = pagos[v.Id]; var c = comprobantes[v.Id];
                return new VentaReporteGerenciaDto(v.Id, Peru(c.FechaEmisionUtc), c.NumeroFormateado, c.ClienteNombre,
                    Metodo(pago.Metodo), v.SubtotalBruto, v.Descuento, pago.MontoConsumo, pago.MontoPropina,
                    v.Detalles.Select(d => new LineaReporteGerenciaDto(d.ProductoId, d.NombreProducto, d.Cantidad, d.PrecioUnitario)).ToArray());
            }).OrderByDescending(v => v.FechaPeru).ToArray();
            var cajas = await ctx.Cajas.AsNoTracking().Where(c => c.Estado == EstadoCaja.Cerrada).ToListAsync();
            var usuarios = await ctx.Usuarios.AsNoTracking().Select(u => new { u.Id, u.NombreUsuario }).ToDictionaryAsync(u => u.Id, u => u.NombreUsuario);
            if (cajas.Any(c => !c.FechaCierreUtc.HasValue || !c.TotalIngresosEfectivo.HasValue || !c.TotalEgresosEfectivo.HasValue ||
                !c.TotalEsperado.HasValue || !c.MontoContado.HasValue || !c.Diferencia.HasValue))
                return Fallo(CodigosErrorPos.EstadoInvalido, "Hay cierres sin arqueo completo. Revise la consistencia de SQLite.");
            var cierres = cajas.Select(c =>
            {
                var pc = ventas.Where(v => v.CajaId == c.Id).Select(v => pagos[v.Id]).ToArray();
                return new CierreReporteGerenciaDto(c.Id, usuarios.GetValueOrDefault(c.UsuarioId, $"ID {c.UsuarioId}"),
                    Peru(c.FechaCierreUtc!.Value), c.MontoInicial, pc.Sum(x => x.MontoConsumo), pc.Sum(x => x.MontoPropina),
                    c.TotalIngresosEfectivo!.Value, c.TotalEgresosEfectivo!.Value, c.TotalEsperado!.Value,
                    c.MontoContado!.Value, c.Diferencia!.Value);
            }).OrderByDescending(c => c.FechaPeru).ToArray();
            return ResultadoOperacion<HistorialGerenciaDto>.Ok(new HistorialGerenciaDto(filas, cierres));
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or ArgumentException or System.IO.IOException)
        {
            return Fallo(CodigosErrorPos.EstadoInvalido, "No fue posible leer el historial de SQLite. " + ex.Message);
        }
    }
}
