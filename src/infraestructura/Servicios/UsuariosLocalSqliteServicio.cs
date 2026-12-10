using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

public sealed class UsuariosLocalSqliteServicio(string ruta, AutenticacionServicio auth) : IUsuariosLocalServicio
{
    private static ResultadoOperacion Error(string mensaje) => ResultadoOperacion.Fallo(CodigosErrorPos.Validacion, mensaje);

    private async Task<bool> AdminAsync(CafeteriaDbContext ctx, SesionUsuarioDto sesion, string? clave = null)
    {
        if (!auth.SesionActiva(sesion) || sesion.Rol != nameof(RolUsuario.Administrador)) return false;
        var admin = await ctx.Usuarios.AsNoTracking().SingleOrDefaultAsync(u => u.Id == sesion.UsuarioId && u.Activo && u.Rol == RolUsuario.Administrador);
        return admin != null && (clave == null || admin.VerificarPassword(clave));
    }

    public async Task<ResultadoOperacion<IReadOnlyList<UsuarioLocalVista>>> ListarAsync(SesionUsuarioDto sesion)
    {
        await using var ctx = ConexionSqlite.CrearContexto(ruta);
        if (!await AdminAsync(ctx, sesion))
            return ResultadoOperacion<IReadOnlyList<UsuarioLocalVista>>.Fallo(CodigosErrorPos.NoAutorizado, "Se requiere un administrador activo.");
        return ResultadoOperacion<IReadOnlyList<UsuarioLocalVista>>.Ok(await ctx.Usuarios.AsNoTracking().OrderBy(u => u.NombreUsuario).Select(u => new UsuarioLocalVista(u.Id, u.NombreUsuario, u.Rol, u.Activo)).ToListAsync());
    }

    private static bool NombreValido(string nombre) => nombre.Length is >= 3 and <= 50 && nombre.All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-');

    public Task<ResultadoOperacion> CrearAsync(string nombre, RolUsuario rol, string clave, string claveAdmin, SesionUsuarioDto sesion) =>
        EjecutarAsync(sesion, claveAdmin, async ctx =>
        {
            var normal = nombre.Trim().ToLowerInvariant();
            if (!NombreValido(normal) || !Enum.IsDefined(rol)) return Error("Usuario inválido (3 a 50 letras, números, guion o guion bajo) o rol inválido.");
            if (await ctx.Usuarios.AnyAsync(u => u.NombreUsuario == normal)) return Error("El usuario ya existe.");
            ctx.Usuarios.Add(Usuario.Crear(normal, clave, rol));
            return ResultadoOperacion.Ok();
        });

    public Task<ResultadoOperacion> CambiarEstadoAsync(int id, bool activo, string claveAdmin, SesionUsuarioDto sesion) =>
        EjecutarAsync(sesion, claveAdmin, async ctx =>
        {
            if (id == sesion.UsuarioId) return Error("No se permite modificar el estado de la cuenta en uso.");
            var u = await ctx.Usuarios.FindAsync(id);
            if (u == null) return Error("Usuario no encontrado.");
            if (!activo && await ctx.Cajas.AnyAsync(c => c.UsuarioId == id && c.Estado == EstadoCaja.Abierta)) return Error("El usuario tiene una caja abierta; cierre el turno primero.");
            if (!activo && u.Rol == RolUsuario.Administrador && !await ctx.Usuarios.AnyAsync(x => x.Id != id && x.Activo && x.Rol == RolUsuario.Administrador)) return Error("Debe permanecer un administrador activo.");
            if (activo) u.Reactivar(); else u.Desactivar();
            return ResultadoOperacion.Ok();
        }, id);

    public Task<ResultadoOperacion> RestablecerClaveAsync(int id, string clave, string claveAdmin, SesionUsuarioDto sesion) =>
        EjecutarAsync(sesion, claveAdmin, async ctx =>
        {
            var u = await ctx.Usuarios.FindAsync(id);
            if (u == null) return Error("Usuario no encontrado.");
            if (id == sesion.UsuarioId) return Error("Para cambiar su propia contraseña utilice Actualizar.");
            u.CambiarPassword(clave);
            return ResultadoOperacion.Ok();
        }, id);

    public Task<ResultadoOperacion> ActualizarAsync(int id, string nombre, RolUsuario rol, string? nuevaClave, string claveAdmin, SesionUsuarioDto sesion) =>
        EjecutarAsync(sesion, claveAdmin, async ctx =>
        {
            var usuario = await ctx.Usuarios.FindAsync(id);
            if (usuario == null) return Error("Usuario no encontrado.");
            string normal = nombre.Trim().ToLowerInvariant();
            if (!NombreValido(normal)) return Error("Nombre inválido: use 3 a 50 letras, números, guion o guion bajo.");
            if (!Enum.IsDefined(rol)) return Error("Rol de usuario inválido.");
            if (await ctx.Usuarios.AnyAsync(u => u.Id != id && u.NombreUsuario == normal)) return Error("El nombre de usuario ya existe.");
            if (id == sesion.UsuarioId && usuario.Rol != rol) return Error("No puede modificar su propio rol.");
            if (usuario.Activo && usuario.Rol == RolUsuario.Administrador && rol != RolUsuario.Administrador &&
                !await ctx.Usuarios.AnyAsync(u => u.Id != id && u.Activo && u.Rol == RolUsuario.Administrador))
                return Error("Debe permanecer un administrador activo.");
            if (usuario.Rol != rol && await ctx.Cajas.AnyAsync(c => c.UsuarioId == id && c.Estado == EstadoCaja.Abierta))
                return Error("Cierre el turno de caja antes de cambiar el rol.");
            if (nuevaClave != null && (string.IsNullOrWhiteSpace(nuevaClave) || nuevaClave.Length < 6))
                return Error("La nueva contraseña debe tener al menos 6 caracteres.");
            if (usuario.NombreUsuario == normal && usuario.Rol == rol && nuevaClave == null)
                return Error("No se detectaron cambios.");
            usuario.ActualizarDatos(normal, rol);
            if (nuevaClave != null) usuario.CambiarPassword(nuevaClave);
            return ResultadoOperacion.Ok();
        }, id);

    private async Task<ResultadoOperacion> EjecutarAsync(SesionUsuarioDto sesion, string claveAdmin, Func<CafeteriaDbContext, Task<ResultadoOperacion>> accion, int? invalidar = null)
    {
        if (string.IsNullOrWhiteSpace(claveAdmin)) return Error("Confirme su contraseña administrativa.");
        try
        {
            await using var ctx = ConexionSqlite.CrearContexto(ruta);
            await using var tx = await ctx.Database.BeginTransactionAsync();
            if (!await AdminAsync(ctx, sesion, claveAdmin)) return ResultadoOperacion.Fallo(CodigosErrorPos.NoAutorizado, "Sesión administrativa o contraseña inválida.");
            var resultado = await accion(ctx);
            if (!resultado.Exitoso) return resultado;
            await ctx.SaveChangesAsync();
            await tx.CommitAsync();
            if (invalidar.HasValue) auth.InvalidarUsuario(invalidar.Value);
            return resultado;
        }
        catch (ArgumentException ex) { return Error(ex.Message); }
        catch (DbUpdateException) { return Error("No se pudo guardar el usuario. Refresque la lista antes de reintentar."); }
    }
}
