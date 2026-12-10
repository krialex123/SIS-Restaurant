using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

public sealed class AutenticacionServicio : ISesionLocalServicio
{
    private static readonly TimeSpan VigenciaAutorizacion = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VigenciaSesion = TimeSpan.FromHours(12);

    private readonly CafeteriaDbContext _contexto;
    private readonly ConcurrentDictionary<Guid, SesionUsuarioDto> _sesionesActivas = new();
    private readonly ConcurrentDictionary<Guid, AutorizacionAdminEmitida> _emitidas = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _consumidas = new();

    public AutenticacionServicio(CafeteriaDbContext contexto)
    {
        _contexto = contexto ?? throw new ArgumentNullException(nameof(contexto));
    }

    public async Task<ResultadoOperacion<SesionUsuarioDto>> IniciarSesionAsync(CredencialesIngreso credenciales)
    {
        if (credenciales is null ||
            string.IsNullOrWhiteSpace(credenciales.NombreUsuario) ||
            string.IsNullOrWhiteSpace(credenciales.Clave))
        {
            return ResultadoOperacion<SesionUsuarioDto>.Fallo(
                CodigosErrorPos.Validacion,
                "Debe indicar usuario y contraseña.");
        }

        string usuarioNormalizado = credenciales.NombreUsuario.Trim().ToLowerInvariant();

        var usuario = await _contexto.Usuarios
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.NombreUsuario == usuarioNormalizado);

        if (usuario is null || !usuario.Activo || !usuario.VerificarPassword(credenciales.Clave))
        {
            return ResultadoOperacion<SesionUsuarioDto>.Fallo(
                CodigosErrorPos.NoAutorizado,
                "Credenciales inválidas o usuario inactivo.");
        }

        var sesion = new SesionUsuarioDto(
            SesionId: Guid.NewGuid(),
            UsuarioId: usuario.Id,
            NombreUsuario: usuario.NombreUsuario,
            Rol: usuario.Rol.ToString(),
            IniciadaUtc: DateTime.UtcNow);

        _sesionesActivas[sesion.SesionId] = sesion;

        return ResultadoOperacion<SesionUsuarioDto>.Ok(sesion);
    }

    public bool SesionActiva(SesionUsuarioDto sesion) =>
        sesion != null && _sesionesActivas.TryGetValue(sesion.SesionId, out var actual) &&
        actual == sesion && DateTime.UtcNow <= actual.IniciadaUtc.Add(VigenciaSesion);

    public void CerrarSesion(Guid sesionId)
    {
        _sesionesActivas.TryRemove(sesionId, out _);
    }

    public void InvalidarUsuario(int usuarioId)
    {
        foreach (var entrada in _sesionesActivas)
            if (entrada.Value.UsuarioId == usuarioId) _sesionesActivas.TryRemove(entrada.Key, out _);
        foreach (var entrada in _emitidas)
            if (entrada.Value.AdminUsuarioId == usuarioId) _emitidas.TryRemove(entrada.Key, out _);
    }

    public ResultadoOperacion ValidarSesionAdministrativaActiva(Guid sesionId, int usuarioId)
    {
        if (sesionId == Guid.Empty || !_sesionesActivas.TryGetValue(sesionId, out var sesion))
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "No existe una sesión local activa asociada a la operación.");
        }

        if (DateTime.UtcNow > sesion.IniciadaUtc.Add(VigenciaSesion))
        {
            _sesionesActivas.TryRemove(sesionId, out _);
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "La sesión local ha expirado.");
        }

        if (sesion.UsuarioId != usuarioId)
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "El usuario de la operación no coincide con la sesión activa.");
        }

        if (!string.Equals(sesion.Rol, nameof(RolUsuario.Administrador), StringComparison.OrdinalIgnoreCase) ||
            !_contexto.Usuarios.AsNoTracking().Any(u => u.Id == usuarioId && u.Activo && u.Rol == RolUsuario.Administrador))
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.PermisoInsuficiente,
                "Se requiere una sesión con rol Administrador.");
        }

        return ResultadoOperacion.Ok();
    }

    public async Task<ResultadoOperacion<AutorizacionAdminEmitida>> ReautenticarAdminAsync(
        CredencialesReautenticacion credenciales)
    {
        if (credenciales is null ||
            string.IsNullOrWhiteSpace(credenciales.UsuarioAdmin) ||
            string.IsNullOrWhiteSpace(credenciales.ClaveAdmin) ||
            string.IsNullOrWhiteSpace(credenciales.TipoOperacion) ||
            string.IsNullOrWhiteSpace(credenciales.ReferenciaOperacion) ||
            string.IsNullOrWhiteSpace(credenciales.Motivo))
        {
            return ResultadoOperacion<AutorizacionAdminEmitida>.Fallo(
                CodigosErrorPos.Validacion,
                "Complete los datos de reautenticación, operación, referencia y motivo.");
        }

        string adminNormalizado = credenciales.UsuarioAdmin.Trim().ToLowerInvariant();

        var admin = await _contexto.Usuarios
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.NombreUsuario == adminNormalizado);

        if (admin is null || !admin.Activo || !admin.VerificarPassword(credenciales.ClaveAdmin))
        {
            return ResultadoOperacion<AutorizacionAdminEmitida>.Fallo(
                CodigosErrorPos.NoAutorizado,
                "Credenciales administrativas inválidas o usuario inactivo.");
        }

        if (admin.Rol != RolUsuario.Administrador)
        {
            return ResultadoOperacion<AutorizacionAdminEmitida>.Fallo(
                CodigosErrorPos.PermisoInsuficiente,
                "El usuario indicado no tiene rol de Administrador.");
        }

        DateTime ahoraUtc = DateTime.UtcNow;
        var autorizacion = new AutorizacionAdminEmitida(
            AutorizacionId: Guid.NewGuid(),
            AdminUsuarioId: admin.Id,
            AdminNombreUsuario: admin.NombreUsuario,
            TipoOperacion: credenciales.TipoOperacion.Trim(),
            ReferenciaOperacion: credenciales.ReferenciaOperacion.Trim(),
            ImporteOValorAutorizado: credenciales.ImporteOValorAutorizado,
            Motivo: credenciales.Motivo.Trim(),
            EmitidaUtc: ahoraUtc,
            ExpiraUtc: ahoraUtc.Add(VigenciaAutorizacion));

        _emitidas[autorizacion.AutorizacionId] = autorizacion;

        return ResultadoOperacion<AutorizacionAdminEmitida>.Ok(autorizacion);
    }

    public ResultadoOperacion ValidarYConsumirAutorizacion(
        AutorizacionAdminEmitida? autorizacion,
        string tipoOperacionEsperado,
        string referenciaOperacionEsperada,
        decimal? importeEsperado = null)
    {
        if (autorizacion is null || autorizacion.AutorizacionId == Guid.Empty)
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "Se requiere una autorización administrativa válida.");
        }

        if (_consumidas.ContainsKey(autorizacion.AutorizacionId))
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.OperacionDuplicada,
                "La autorización administrativa ya fue utilizada.");
        }

        if (!_emitidas.TryGetValue(autorizacion.AutorizacionId, out var emitida) || emitida != autorizacion)
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "La autorización administrativa no es reconocida.");
        }

        DateTime ahoraUtc = DateTime.UtcNow;
        if (ahoraUtc > emitida.ExpiraUtc)
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "La autorización administrativa ha expirado.");
        }

        if (!string.Equals(emitida.TipoOperacion, tipoOperacionEsperado, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(emitida.ReferenciaOperacion, referenciaOperacionEsperada, StringComparison.Ordinal))
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "La autorización no corresponde a la operación o referencia solicitada.");
        }

        if (importeEsperado.HasValue && emitida.ImporteOValorAutorizado != importeEsperado.Value)
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.NoAutorizado,
                "El importe o valor autorizado no coincide con la operación.");
        }

        if (!_contexto.Usuarios.AsNoTracking().Any(u => u.Id == emitida.AdminUsuarioId && u.Activo && u.Rol == RolUsuario.Administrador))
            return ResultadoOperacion.Fallo(CodigosErrorPos.NoAutorizado, "Administrador inactivo.");

        if (!_consumidas.TryAdd(autorizacion.AutorizacionId, ahoraUtc))
        {
            return ResultadoOperacion.Fallo(
                CodigosErrorPos.OperacionDuplicada,
                "La autorización administrativa ya fue consumida.");
        }

        return ResultadoOperacion.Ok();
    }
}
