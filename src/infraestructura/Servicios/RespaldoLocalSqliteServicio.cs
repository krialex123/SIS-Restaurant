using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

public sealed class RespaldoLocalSqliteServicio(string ruta, AutenticacionServicio auth) : IRespaldoLocalServicio
{
    private static ResultadoOperacion<ResultadoRespaldoDto> Fallo(string mensaje, string codigo = CodigosErrorPos.ConflictoRespaldo) =>
        ResultadoOperacion<ResultadoRespaldoDto>.Fallo(codigo, mensaje);

    public Task<ResultadoOperacion<ResultadoRespaldoDto>> CrearAsync(string destino, SesionUsuarioDto sesion, string claveAdmin) =>
        EjecutarAsync(ruta, destino, sesion, claveAdmin, false);

    public Task<ResultadoOperacion<ResultadoRespaldoDto>> RecuperarCopiaAsync(string respaldo, string destino, SesionUsuarioDto sesion, string claveAdmin) =>
        EjecutarAsync(respaldo, destino, sesion, claveAdmin, true);

    private async Task<ResultadoOperacion<ResultadoRespaldoDto>> EjecutarAsync(string origen, string destino, SesionUsuarioDto sesion, string clave, bool recuperar)
    {
        try
        {
            if (!auth.SesionActiva(sesion) || !auth.ValidarSesionAdministrativaActiva(sesion.SesionId, sesion.UsuarioId).Exitoso || string.IsNullOrWhiteSpace(clave))
                return Fallo("Se requiere una sesión administrativa vigente y su contraseña.", CodigosErrorPos.NoAutorizado);
            var activa = Path.GetFullPath(ruta);
            var fuente = Path.GetFullPath(origen);
            var salida = Path.GetFullPath(destino);
            if (!File.Exists(activa) || !File.Exists(fuente) || ruta == ":memory:") return Fallo("No existe la base de datos de origen.");
            if (recuperar && Iguales(activa, fuente)) return Fallo("Seleccione un respaldo, no la base activa.");
            if (Iguales(activa, salida) || Iguales(fuente, salida) || ExisteArchivoOSidecar(salida) || !string.Equals(Path.GetExtension(salida), ".db", StringComparison.OrdinalIgnoreCase))
                return Fallo("El destino debe ser un archivo .db nuevo y distinto de la base activa y del origen.");
            string operacion = recuperar ? "RecuperarCopiaSqlite" : "CrearRespaldoSqlite";
            string referencia = fuente + " -> " + salida;
            var permiso = await auth.ReautenticarAdminAsync(new CredencialesReautenticacion(sesion.NombreUsuario, clave, operacion, referencia, null, recuperar ? "Recuperación aislada" : "Respaldo local"));
            if (!permiso.Exitoso || permiso.Valor is null || permiso.Valor.AdminUsuarioId != sesion.UsuarioId ||
                !auth.ValidarYConsumirAutorizacion(permiso.Valor, operacion, referencia).Exitoso)
                return Fallo("No se pudo autorizar la operación.", CodigosErrorPos.NoAutorizado);
            string[] migraciones;
            await using (var ctx = ConexionSqlite.CrearContexto(activa)) migraciones = ctx.Database.GetMigrations().ToArray();
            return await Task.Run(() => Copiar(activa, fuente, salida, migraciones));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or ArgumentException or InvalidOperationException or NotSupportedException)
        { return Fallo("No se pudo completar el respaldo o recuperación: " + ex.Message); }
    }

    private static bool Iguales(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool ExisteArchivoOSidecar(string p) => new[] { p, p + "-wal", p + "-shm", p + "-journal" }.Any(x => File.Exists(x) || Directory.Exists(x));
    private static SqliteConnection Abrir(string archivo, SqliteOpenMode modo)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = archivo, Mode = modo, Pooling = false, DefaultTimeout = 5 }.ToString());
        try { c.Open(); return c; } catch { c.Dispose(); throw; }
    }
    private static string[] Consultar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var filas = new List<string>();
        while (reader.Read()) filas.Add(reader.GetString(0));
        return filas.ToArray();
    }
    private static string[] Esquema(SqliteConnection c) => Consultar(c, "SELECT type || ':' || name || ':' || tbl_name || ':' || coalesce(sql, '') FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name");
    private static string[] Migraciones(SqliteConnection c) => Consultar(c, "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId");
    private static void Validar(SqliteConnection c, string[] esquema, string[] migraciones)
    {
        if (!Consultar(c, "PRAGMA integrity_check").SequenceEqual(new[] { "ok" })) throw new InvalidOperationException("La copia no supera la comprobación de integridad SQLite.");
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_key_check";
            using var reader = cmd.ExecuteReader();
            if (reader.Read()) throw new InvalidOperationException("La copia contiene relaciones inválidas.");
        }
        if (!Esquema(c).SequenceEqual(esquema) || !Migraciones(c).SequenceEqual(migraciones))
            throw new InvalidOperationException("El esquema o las migraciones no coinciden con esta versión del POS.");
    }
    private static ResultadoOperacion<ResultadoRespaldoDto> Copiar(string activa, string fuente, string salida, string[] migraciones)
    {
        string[] esquema;
        using (var c = Abrir(activa, SqliteOpenMode.ReadOnly))
        {
            esquema = Esquema(c);
            if (migraciones.Length == 0 || !Migraciones(c).SequenceEqual(migraciones)) return Fallo("La base activa no coincide con las migraciones de esta versión.");
        }
        string temporal = Path.Combine(Path.GetDirectoryName(salida)!, $".pos-copia-{Guid.NewGuid():N}.db");
        if (!Directory.Exists(Path.GetDirectoryName(salida))) return Fallo("La carpeta de destino no existe.");
        try
        {
            using (var reservado = new FileStream(temporal, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            using (var o = Abrir(fuente, SqliteOpenMode.ReadOnly))
            using (var d = Abrir(temporal, SqliteOpenMode.ReadWrite))
            {
                o.BackupDatabase(d);
                using var cmd = d.CreateCommand(); cmd.CommandText = "PRAGMA journal_mode=DELETE";
                if (!string.Equals(cmd.ExecuteScalar()?.ToString(), "delete", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("No se pudo finalizar una copia autónoma.");
                Validar(d, esquema, migraciones);
            }
            if (ExisteArchivoOSidecar(salida)) return Fallo("El destino ya existe. No se sobrescribió.");
            File.Move(temporal, salida, false);
            return ResultadoOperacion<ResultadoRespaldoDto>.Ok(new(salida, migraciones[^1], DateTime.UtcNow));
        }
        finally
        {
            foreach (var p in new[] { temporal, temporal + "-wal", temporal + "-shm", temporal + "-journal" })
                if (File.Exists(p)) File.Delete(p);
        }
    }
}
