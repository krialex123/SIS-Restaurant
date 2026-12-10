namespace PosCafeteria.Dominio.Contratos;

// Variante local segura: la recuperación nunca reemplaza la BD activa.
public interface IRespaldoLocalServicio
{
    Task<ResultadoOperacion<ResultadoRespaldoDto>> CrearAsync(string destino, SesionUsuarioDto sesion, string claveAdmin);
    Task<ResultadoOperacion<ResultadoRespaldoDto>> RecuperarCopiaAsync(string respaldo, string destino, SesionUsuarioDto sesion, string claveAdmin);
}
