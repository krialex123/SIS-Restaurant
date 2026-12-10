using System.Collections.Generic;
using System.Threading.Tasks;
using PosCafeteria.Dominio;

namespace PosCafeteria.Dominio.Contratos;

public sealed record UsuarioLocalVista(int Id, string NombreUsuario, RolUsuario Rol, bool Activo);

public interface IUsuariosLocalServicio
{
    Task<ResultadoOperacion<IReadOnlyList<UsuarioLocalVista>>> ListarAsync(SesionUsuarioDto sesion);
    Task<ResultadoOperacion> CrearAsync(string nombre, RolUsuario rol, string clave, string claveAdmin, SesionUsuarioDto sesion);
    Task<ResultadoOperacion> CambiarEstadoAsync(int id, bool activo, string claveAdmin, SesionUsuarioDto sesion);
    Task<ResultadoOperacion> RestablecerClaveAsync(int id, string clave, string claveAdmin, SesionUsuarioDto sesion);
    Task<ResultadoOperacion> ActualizarAsync(int id, string nombre, RolUsuario rol, string? nuevaClave, string claveAdmin, SesionUsuarioDto sesion);
}