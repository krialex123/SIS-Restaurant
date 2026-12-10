using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

// Reutiliza Caja.CalcularTotalesEfectivo y Caja.Cerrar. No suma los pagos digitales a la gaveta.
public sealed partial class AperturaCajaSqliteServicio
{
    private async Task<Usuario?> UsuarioCajaAsync(CafeteriaDbContext ctx, SesionUsuarioDto sesion) =>
        !_auth.SesionActiva(sesion) ? null : await ctx.Usuarios.AsNoTracking().SingleOrDefaultAsync(u =>
            u.Id == sesion.UsuarioId && u.Activo && (u.Rol == RolUsuario.Administrador || u.Rol == RolUsuario.Cajero));

    private static bool PuedeOperar(Caja caja, Usuario usuario) => caja.Estado == EstadoCaja.Abierta &&
        (usuario.Id == caja.UsuarioId || usuario.Rol == RolUsuario.Administrador);

    private static async Task<ArqueoCajaDto> CrearArqueoAsync(CafeteriaDbContext ctx, Caja caja, Usuario usuario)
    {
        var movimientos = await ctx.MovimientosCaja.AsNoTracking().Where(m => m.CajaId == caja.Id).OrderBy(m => m.Id).ToListAsync();
        var pagos = await ctx.Pagos.AsNoTracking().Where(p => p.CajaId == caja.Id && ctx.Ventas.Any(v => v.Id == p.VentaId && v.Estado == EstadoVenta.Confirmada)).ToListAsync();
        var totales = caja.CalcularTotalesEfectivo(movimientos);
        return new ArqueoCajaDto(caja.Id, caja.UsuarioId, caja.FechaAperturaUtc, caja.FechaCierreUtc,
            caja.MontoInicial, caja.TotalIngresosEfectivo ?? totales.IngresosEfectivo,
            caja.TotalEgresosEfectivo ?? totales.EgresosEfectivo, caja.TotalEsperado ?? totales.Esperado,
            caja.MontoContado, caja.Diferencia,
            pagos.Where(p => p.Metodo == MetodoPago.Efectivo).Sum(p => p.MontoTotal),
            pagos.Where(p => p.Metodo == MetodoPago.YapePlin).Sum(p => p.MontoTotal),
            pagos.Where(p => p.Metodo == MetodoPago.Tarjeta).Sum(p => p.MontoTotal), pagos.Count,
            PuedeOperar(caja, usuario), movimientos.Where(m => m.MetodoPago == MetodoPago.Efectivo).Select(m => new MovimientoCajaVistaDto(m.Id, m.FechaUtc, m.Tipo.ToString(), m.Origen.ToString(), m.Concepto, m.Monto)).ToList());
    }

    public async Task<ResultadoOperacion<ArqueoCajaDto?>> ConsultarArqueoAsync(SesionUsuarioDto sesion)
    {
        await using var ctx = ConexionSqlite.CrearContexto(_ruta);
        var usuario = await UsuarioCajaAsync(ctx, sesion);
        if (usuario is null) return ResultadoOperacion<ArqueoCajaDto?>.Fallo(CodigosErrorPos.NoAutorizado, "Sesión no vigente.");
        var abiertas = await ctx.Cajas.AsNoTracking().Where(c => c.Estado == EstadoCaja.Abierta).Take(2).ToListAsync();
        if (abiertas.Count > 1) return ResultadoOperacion<ArqueoCajaDto?>.Fallo(CodigosErrorPos.EstadoInvalido, "Hay varios turnos abiertos.");
        var caja = abiertas.SingleOrDefault() ?? await ctx.Cajas.AsNoTracking().Where(c => c.Estado == EstadoCaja.Cerrada &&
            (c.UsuarioId == usuario.Id || usuario.Rol == RolUsuario.Administrador)).OrderByDescending(c => c.Id).FirstOrDefaultAsync();
        if (caja is not null && caja.UsuarioId != usuario.Id && usuario.Rol != RolUsuario.Administrador)
            return ResultadoOperacion<ArqueoCajaDto?>.Fallo(CodigosErrorPos.PermisoInsuficiente, "El turno pertenece a otro usuario.");
        return ResultadoOperacion<ArqueoCajaDto?>.Ok(caja is null ? null : await CrearArqueoAsync(ctx, caja, usuario));
    }

    public async Task<ResultadoOperacion> RegistrarMovimientoCajaAsync(RegistrarMovimientoCajaRequest r, SesionUsuarioDto sesion)
    {
        if (r is null || r.UsuarioId != sesion.UsuarioId || r.TurnoId <= 0 || r.Monto <= 0 || decimal.Round(r.Monto, 2) != r.Monto ||
            string.IsNullOrWhiteSpace(r.Motivo) || r.Motivo.Length > 250 || (r.TipoMovimiento != "Ingreso" && r.TipoMovimiento != "Egreso"))
            return ResultadoOperacion.Fallo(CodigosErrorPos.Validacion, "Indique tipo, monto positivo (dos decimales) y motivo (hasta 250 caracteres).");
        await using var ctx = ConexionSqlite.CrearContexto(_ruta);
        try
        {
            await using var tx = await ctx.Database.BeginTransactionAsync();
            var usuario = await UsuarioCajaAsync(ctx, sesion);
            if (usuario is null) return ResultadoOperacion.Fallo(CodigosErrorPos.NoAutorizado, "Sesión no vigente.");
            var caja = await ctx.Cajas.SingleOrDefaultAsync(c => c.Id == r.TurnoId);
            if (caja is null || caja.Estado != EstadoCaja.Abierta) return ResultadoOperacion.Fallo(CodigosErrorPos.TurnoCerradoOInexistente, "Turno no abierto.");
            if (!PuedeOperar(caja, usuario)) return ResultadoOperacion.Fallo(CodigosErrorPos.PermisoInsuficiente, "No puede operar este turno.");
            var tipo = r.TipoMovimiento == "Ingreso" ? TipoMovimientoCaja.Ingreso : TipoMovimientoCaja.Egreso;
            var movimientos = await ctx.MovimientosCaja.Where(m => m.CajaId == caja.Id).ToListAsync();
            if (tipo == TipoMovimientoCaja.Egreso && r.Monto > caja.CalcularTotalesEfectivo(movimientos).Esperado)
                return ResultadoOperacion.Fallo(CodigosErrorPos.Validacion, "Egreso superior al efectivo esperado.");
            ctx.MovimientosCaja.Add(CajaMovimiento.Crear(caja.Id, usuario.Id, tipo,
                tipo == TipoMovimientoCaja.Ingreso ? OrigenMovimientoCaja.IngresoManual : OrigenMovimientoCaja.Gasto,
                MetodoPago.Efectivo, r.Monto, r.Motivo));
            await ctx.SaveChangesAsync();
            await tx.CommitAsync();
            return ResultadoOperacion.Ok();
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException or InvalidOperationException or ArgumentException or OverflowException)
        { return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo confirmar el movimiento. Actualice y compruebe el historial antes de reintentar."); }
    }

    public async Task<ResultadoOperacion<ResumenCierreDto>> CerrarTurnoAsync(CerrarTurnoRequest r, ArqueoCajaDto vista, SesionUsuarioDto sesion)
    {
        if (r is null || vista is null || r.UsuarioId != sesion.UsuarioId || r.TurnoId != vista.TurnoId || r.EfectivoContado < 0 || decimal.Round(r.EfectivoContado, 2) != r.EfectivoContado)
            return ResultadoOperacion<ResumenCierreDto>.Fallo(CodigosErrorPos.Validacion, "Efectivo contado inválido.");
        await using var ctx = ConexionSqlite.CrearContexto(_ruta);
        try
        {
            await using var tx = await ctx.Database.BeginTransactionAsync();
            var usuario = await UsuarioCajaAsync(ctx, sesion);
            if (usuario is null) return ResultadoOperacion<ResumenCierreDto>.Fallo(CodigosErrorPos.NoAutorizado, "Sesión no vigente.");
            var caja = await ctx.Cajas.SingleOrDefaultAsync(c => c.Id == r.TurnoId);
            if (caja is null || caja.Estado != EstadoCaja.Abierta) return ResultadoOperacion<ResumenCierreDto>.Fallo(CodigosErrorPos.TurnoCerradoOInexistente, "Turno no abierto.");
            if (!PuedeOperar(caja, usuario)) return ResultadoOperacion<ResumenCierreDto>.Fallo(CodigosErrorPos.PermisoInsuficiente, "No puede cerrar este turno.");
            var actual = await CrearArqueoAsync(ctx, caja, usuario);
            if (actual.Esperado != vista.Esperado || actual.CantidadPagos != vista.CantidadPagos || !actual.Movimientos.SequenceEqual(vista.Movimientos))
                return ResultadoOperacion<ResumenCierreDto>.Fallo(CodigosErrorPos.EstadoInvalido, "El turno cambió. Actualice el arqueo y vuelva a contar.");
            var movimientos = await ctx.MovimientosCaja.Where(m => m.CajaId == caja.Id).ToListAsync();
            caja.Cerrar(r.EfectivoContado, movimientos);
            await ctx.SaveChangesAsync();
            var resumen = new ResumenCierreDto(caja.Id, caja.TotalEsperado!.Value, caja.MontoContado!.Value, caja.Diferencia!.Value,
                actual.YapePlin + actual.Tarjeta, caja.FechaCierreUtc!.Value);
            await tx.CommitAsync();
            return ResultadoOperacion<ResumenCierreDto>.Ok(resumen);
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException or InvalidOperationException or ArgumentException or OverflowException)
        { return ResultadoOperacion<ResumenCierreDto>.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo confirmar el cierre. Actualice el estado antes de reintentar."); }
    }
}
