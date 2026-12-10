using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

// Adaptación acotada de CajaServicio.AbrirTurnoAsync con consulta, sesión y transacción.
public sealed partial class AperturaCajaSqliteServicio : IAperturaCajaServicio
{
    private readonly string _ruta;
    private readonly AutenticacionServicio _auth;
    public AperturaCajaSqliteServicio(string ruta, AutenticacionServicio auth) { _ruta = ruta; _auth = auth; }

    private async Task<bool> SesionValidaAsync(CafeteriaDbContext ctx, SesionUsuarioDto sesion) =>
        _auth.SesionActiva(sesion) && await ctx.Usuarios.AsNoTracking().AnyAsync(u => u.Id == sesion.UsuarioId && u.Activo);

    public async Task<ResultadoOperacion<TurnoAbiertoDto?>> ConsultarTurnoAsync(SesionUsuarioDto sesion)
    {
        await using var ctx = ConexionSqlite.CrearContexto(_ruta);
        if (!await SesionValidaAsync(ctx, sesion)) return ResultadoOperacion<TurnoAbiertoDto?>.Fallo(CodigosErrorPos.NoAutorizado, "Sesión no vigente.");
        var abiertas = await ctx.Cajas.AsNoTracking().Where(c => c.Estado == EstadoCaja.Abierta).Take(2).ToListAsync();
        if (abiertas.Count > 1) return ResultadoOperacion<TurnoAbiertoDto?>.Fallo(CodigosErrorPos.EstadoInvalido, "Hay varios turnos abiertos; consulta al responsable de caja.");
        var c = abiertas.SingleOrDefault();
        return ResultadoOperacion<TurnoAbiertoDto?>.Ok(c == null ? null : new TurnoAbiertoDto(c.Id, c.UsuarioId, c.MontoInicial, c.FechaAperturaUtc));
    }

    public async Task<ResultadoOperacion<int>> AbrirTurnoAsync(AbrirTurnoRequest request, SesionUsuarioDto sesion)
    {
        if (request.UsuarioId != sesion.UsuarioId || request.MontoApertura < 0 || decimal.Round(request.MontoApertura, 2) != request.MontoApertura)
            return ResultadoOperacion<int>.Fallo(CodigosErrorPos.Validacion, "Usuario o monto inválido (máximo dos decimales).");
        await using var ctx = ConexionSqlite.CrearContexto(_ruta);
        try
        {
            await using var tx = await ctx.Database.BeginTransactionAsync();
            if (!await SesionValidaAsync(ctx, sesion)) return ResultadoOperacion<int>.Fallo(CodigosErrorPos.NoAutorizado, "Sesión no vigente.");
            if (await ctx.Cajas.AnyAsync(c => c.Estado == EstadoCaja.Abierta))
                return ResultadoOperacion<int>.Fallo(CodigosErrorPos.TurnoYaAbierto, "Ya existe un turno abierto.");
            var caja = Caja.Abrir(request.UsuarioId, request.MontoApertura);
            ctx.Cajas.Add(caja);
            await ctx.SaveChangesAsync();
            await tx.CommitAsync();
            return ResultadoOperacion<int>.Ok(caja.Id);
        }
        catch (DbUpdateException) { return ResultadoOperacion<int>.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo abrir el turno."); }
    }
}
