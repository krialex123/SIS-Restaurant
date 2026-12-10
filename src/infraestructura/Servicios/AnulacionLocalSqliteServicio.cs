using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

// Adaptación de CajaServicio.AnularVentaAsync al esquema SQLite vigente.
// Alcance: ventas del turno original aún abierto; no altera arqueos cerrados.
public sealed class AnulacionLocalSqliteServicio(string ruta, AutenticacionServicio auth) : IAnulacionLocalServicio
{
    private async Task<bool> AdminAsync(CafeteriaDbContext ctx, SesionUsuarioDto sesion) =>
        auth.SesionActiva(sesion) && sesion.Rol == nameof(RolUsuario.Administrador) &&
        await ctx.Usuarios.AsNoTracking().AnyAsync(u => u.Id == sesion.UsuarioId && u.Activo && u.Rol == RolUsuario.Administrador);

    public async Task<ResultadoOperacion<IReadOnlyList<VentaAnulacionVista>>> ConsultarAsync(SesionUsuarioDto sesion)
    {
        await using var ctx = ConexionSqlite.CrearContexto(ruta);
        if (!await AdminAsync(ctx, sesion)) return ResultadoOperacion<IReadOnlyList<VentaAnulacionVista>>.Fallo(CodigosErrorPos.NoAutorizado, "Se requiere administrador activo.");
        var ventas = await ctx.Ventas.AsNoTracking().Where(v => !EF.Property<bool>(v, "EsHistorica") && (v.Estado == EstadoVenta.Confirmada || v.Estado == EstadoVenta.Anulada)).OrderByDescending(v => v.Id).ToListAsync();
        var pagos = await ctx.Pagos.AsNoTracking().ToDictionaryAsync(p => p.VentaId);
        var comprobantes = await ctx.Comprobantes.AsNoTracking().ToDictionaryAsync(c => c.VentaId);
        var abiertas = await ctx.Cajas.AsNoTracking().Where(c => c.Estado == EstadoCaja.Abierta).Select(c => c.Id).ToListAsync();
        var reembolsos = await ctx.MovimientosCaja.AsNoTracking().Where(m => m.Origen == OrigenMovimientoCaja.Reembolso).ToListAsync();
        var filas = ventas.Where(v => pagos.ContainsKey(v.Id) && comprobantes.ContainsKey(v.Id)).Select(v =>
        {
            var p = pagos[v.Id]; var c = comprobantes[v.Id];
            return new VentaAnulacionVista(v.Id, v.CajaId ?? 0, DateTime.SpecifyKind(c.FechaEmisionUtc, DateTimeKind.Utc).AddHours(-5), c.NumeroFormateado, c.ClienteNombre,
                p.Metodo.ToString(), p.MontoTotal, v.Estado.ToString(), v.Estado == EstadoVenta.Confirmada && abiertas.Count == 1 && abiertas[0] == v.CajaId && p.MontoTotal > 0 && p.MontoPropina == 0 && (p.Metodo is MetodoPago.Efectivo or MetodoPago.YapePlin or MetodoPago.Tarjeta),
                reembolsos.FirstOrDefault(m => m.VentaId == v.Id)?.Observacion);
        }).ToArray();
        return ResultadoOperacion<IReadOnlyList<VentaAnulacionVista>>.Ok(filas);
    }

    public async Task<ResultadoOperacion> AnularAsync(AnularVentaRequest r, SesionUsuarioDto sesion, string? referenciaExterna)
    {
        if (r is null || r.IdentificadorOperacion == Guid.Empty || r.VentaId <= 0 || r.TurnoActualId <= 0 || r.Autorizacion is null ||
            r.Autorizacion.AdminUsuarioId != sesion.UsuarioId || string.IsNullOrWhiteSpace(r.Autorizacion.Motivo) || r.Autorizacion.Motivo.Length > 250)
            return ResultadoOperacion.Fallo(CodigosErrorPos.Validacion, "Solicitud o motivo inválido.");
        await using var ctx = ConexionSqlite.CrearContexto(ruta);
        try
        {
            await using var tx = await ctx.Database.BeginTransactionAsync();
            if (!await AdminAsync(ctx, sesion)) return ResultadoOperacion.Fallo(CodigosErrorPos.NoAutorizado, "Se requiere administrador activo.");
            var venta = await ctx.Ventas.Include(v => v.Detalles).SingleOrDefaultAsync(v => v.Id == r.VentaId && !EF.Property<bool>(v, "EsHistorica"));
            if (venta is null || venta.Estado != EstadoVenta.Confirmada || venta.CajaId != r.TurnoActualId || venta.Detalles.Count == 0)
                return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "Venta no anulable o ya anulada.");
            var cajas = await ctx.Cajas.Where(c => c.Estado == EstadoCaja.Abierta).Take(2).ToListAsync();
            if (cajas.Count != 1 || cajas[0].Id != r.TurnoActualId) return ResultadoOperacion.Fallo(CodigosErrorPos.TurnoCerradoOInexistente, "Solo se anulan ventas del turno original abierto.");
            var pago = await ctx.Pagos.SingleOrDefaultAsync(p => p.VentaId == venta.Id);
            var comprobante = await ctx.Comprobantes.SingleOrDefaultAsync(c => c.VentaId == venta.Id);
            if (pago is null || comprobante is null || pago.CajaId != r.TurnoActualId || pago.MontoConsumo != venta.Total || pago.MontoTotal != venta.Total || pago.MontoPropina != 0 || comprobante.Total != pago.MontoTotal || pago.MontoTotal <= 0)
                return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "Pago o comprobante inconsistente; esta fase no admite propinas ni cobro cero.");
            bool efectivo = pago.Metodo == MetodoPago.Efectivo;
            if (!efectivo && (!(pago.Metodo is MetodoPago.YapePlin or MetodoPago.Tarjeta) || !r.ReembolsoExternoVerificado || string.IsNullOrWhiteSpace(referenciaExterna) || referenciaExterna.Trim().Length > 150))
                return ResultadoOperacion.Fallo(CodigosErrorPos.Validacion, "Verifique el reembolso externo y registre su referencia (máximo 150 caracteres).");
            var movCaja = await ctx.MovimientosCaja.Where(m => m.CajaId == r.TurnoActualId).ToListAsync();
            if (movCaja.Any(m => m.VentaId == venta.Id && m.Origen == OrigenMovimientoCaja.Reembolso) ||
                (efectivo && (movCaja.Where(m => m.VentaId == venta.Id && m.Origen == OrigenMovimientoCaja.Venta && m.Tipo == TipoMovimientoCaja.Ingreso && m.MetodoPago == MetodoPago.Efectivo).Sum(m => m.Monto) != pago.MontoTotal || cajas[0].CalcularTotalesEfectivo(movCaja).Esperado < pago.MontoTotal)))
                return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "Reembolso existente, ingreso inconsistente o efectivo insuficiente.");
            var salidas = await ctx.MovimientosStock.Where(m => m.VentaId == venta.Id).ToListAsync();
            var cantidades = venta.Detalles.GroupBy(d => d.ProductoId).ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));
            if (salidas.Any(m => m.Tipo != TipoMovimientoStock.SalidaProducto) || salidas.Select(m => m.ProductoId).Distinct().Count() != cantidades.Count || cantidades.Any(kv => salidas.Where(m => m.ProductoId == kv.Key).Sum(m => m.Cantidad) != kv.Value))
                return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "No coincide el historial de salidas de stock.");
            var ids = cantidades.Keys.ToArray();
            var productos = await ctx.Productos.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            if (productos.Count != cantidades.Count) return ResultadoOperacion.Fallo(CodigosErrorPos.NoEncontrado, "Faltan productos de la venta.");
            var autorizacion = auth.ValidarYConsumirAutorizacion(r.Autorizacion, "ANULAR_VENTA", venta.Id.ToString(), venta.Total);
            if (!autorizacion.Exitoso) return autorizacion;
            venta.Anular();
            foreach (var kv in cantidades)
            {
                productos[kv.Key].ReponerStock(kv.Value);
                ctx.MovimientosStock.Add(MovimientoStock.Crear(kv.Key, sesion.UsuarioId, TipoMovimientoStock.EntradaProducto, kv.Value, $"Anulación venta #{venta.Id}: {r.Autorizacion.Motivo.Trim()}", venta.Id));
            }
            ctx.MovimientosCaja.Add(CajaMovimiento.Crear(r.TurnoActualId, sesion.UsuarioId, TipoMovimientoCaja.Egreso, OrigenMovimientoCaja.Reembolso, pago.Metodo, pago.MontoTotal,
                $"Reembolso venta #{venta.Id}", venta.Id, efectivo ? r.IdentificadorOperacion.ToString() : referenciaExterna!.Trim(), r.Autorizacion.Motivo.Trim()));
            await ctx.SaveChangesAsync();
            await tx.CommitAsync();
            return ResultadoOperacion.Ok();
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException or InvalidOperationException or ArgumentException or OverflowException)
        {
            return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo registrar la anulación. Actualice el historial y verifique el reembolso antes de repetir.");
        }
    }
}
