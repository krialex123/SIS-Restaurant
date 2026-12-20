using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace PosCafeteria.Infraestructura.Servicios;

public sealed record PedidoLocalQr(Guid Id, long Version, string Estado, string Datos, string? ResultadoDecision)
{
    public bool PuedeDecidir { get; init; }
    public bool? AceptarLocal { get; init; }
}
internal sealed record DecisionLocal(Guid PedidoId, bool Aceptar, string? Motivo);

/// <summary>La bandeja y la cola usan el archivo existente del POS, sin migrarlo al iniciar.</summary>
public sealed class BandejaQrLocal
{
    private readonly string _cadena;
    internal Guid EmpresaId { get; }
    internal Guid SucursalId { get; }
    internal Guid DispositivoId { get; }

    public BandejaQrLocal(string ruta, Guid empresaId, Guid sucursalId, Guid dispositivoId)
    {
        if (empresaId == Guid.Empty || sucursalId == Guid.Empty || dispositivoId == Guid.Empty)
            throw new ArgumentException("Faltan los identificadores de la caja.");
        EmpresaId = empresaId;
        SucursalId = sucursalId;
        DispositivoId = dispositivoId;
        _cadena = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(ruta), Mode = SqliteOpenMode.ReadWrite,
            ForeignKeys = true, Pooling = false, DefaultTimeout = 3
        }.ToString();
    }

    private SqliteConnection Abrir()
    {
        var db = new SqliteConnection(_cadena);
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private SqliteCommand Comando(SqliteConnection db, SqliteTransaction? tx, string sql)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$e", EmpresaId.ToString());
        cmd.Parameters.AddWithValue("$s", SucursalId.ToString());
        cmd.Parameters.AddWithValue("$d", DispositivoId.ToString());
        return cmd;
    }

    internal void Vincular(bool decidir)
    {
        using var db = Abrir();
        using var tx = db.BeginTransaction();
        using var cmd = Comando(db, tx, """
            INSERT INTO OrigenPedidosQr(Unico,EmpresaId,SucursalId,DispositivoId,Decidir)
            VALUES(1,$e,$s,$d,$permiso)
            ON CONFLICT(Unico) DO UPDATE SET Decidir=excluded.Decidir
            WHERE EmpresaId=$e AND SucursalId=$s AND DispositivoId=$d
            """);
        cmd.Parameters.AddWithValue("$permiso", decidir);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidDataException("El archivo SQLite pertenece a otra caja.");
        tx.Commit();
    }

    public IReadOnlyList<PedidoLocalQr> Leer()
    {
        using var db = Abrir();
        using var cmd = Comando(db, null, """
            SELECT p.Id,p.Version,p.Estado,p.Datos,d.Resultado,d.Aceptar,o.Decidir
            FROM PedidoQrLocal p LEFT JOIN DecisionQrPendiente d ON d.PedidoId=p.Id
            JOIN OrigenPedidosQr o ON o.EmpresaId=$e AND o.SucursalId=$s AND o.DispositivoId=$d
            ORDER BY p.ActualizadoUtc DESC,p.Id
            """);
        using var r = cmd.ExecuteReader();
        var filas = new List<PedidoLocalQr>();
        while (r.Read())
            filas.Add(new(Guid.Parse(r.GetString(0)), r.GetInt64(1), r.GetString(2),
                r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4))
            {
                AceptarLocal = r.IsDBNull(5) ? null : r.GetBoolean(5),
                PuedeDecidir = r.GetBoolean(6)
            });
        return filas;
    }

    // Una decisión local es provisional hasta recibir la respuesta central.
    public void Encolar(Guid pedidoId, bool aceptar, string? motivo = null)
    {
        motivo = motivo?.Trim();
        if (aceptar != string.IsNullOrEmpty(motivo) || motivo is { Length: > 200 })
            throw new ArgumentException("Solo el rechazo requiere motivo, de 1 a 200 caracteres.");
        using var db = Abrir();
        using var cmd = Comando(db, null, """
            INSERT INTO DecisionQrPendiente(PedidoId,Aceptar,Motivo)
            SELECT Id,$aceptar,$motivo FROM PedidoQrLocal WHERE Id=$id AND Estado='Enviado'
              AND EXISTS (SELECT 1 FROM OrigenPedidosQr WHERE EmpresaId=$e AND SucursalId=$s AND DispositivoId=$d AND Decidir=1)
            ON CONFLICT(PedidoId) DO NOTHING
            """);
        cmd.Parameters.AddWithValue("$id", pedidoId.ToString());
        cmd.Parameters.AddWithValue("$aceptar", aceptar);
        cmd.Parameters.AddWithValue("$motivo", aceptar ? DBNull.Value : (object)motivo!);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Verifica permiso, pedido y decisiones previas.");
    }

    internal List<DecisionLocal> Pendientes()
    {
        using var db = Abrir();
        using var cmd = Comando(db, null, """
            SELECT PedidoId,Aceptar,Motivo FROM DecisionQrPendiente WHERE Resultado='pendiente'
              AND EXISTS (SELECT 1 FROM OrigenPedidosQr WHERE EmpresaId=$e AND SucursalId=$s AND DispositivoId=$d AND Decidir=1)
            ORDER BY CreadaUtc,PedidoId LIMIT 25
            """);
        using var r = cmd.ExecuteReader();
        var lista = new List<DecisionLocal>();
        while (r.Read()) lista.Add(new(Guid.Parse(r.GetString(0)), r.GetBoolean(1),
            r.IsDBNull(2) ? null : r.GetString(2)));
        return lista;
    }

    internal void Guardar(Guid id, long minima, JsonElement pedido, string? resultado = null)
    {
        var version = pedido.GetProperty("versionPedido").GetInt64();
        var estado = pedido.GetProperty("estado").GetString();
        if (pedido.GetProperty("id").GetGuid() != id || pedido.GetProperty("sucursalId").GetGuid() != SucursalId
            || version < minima || string.IsNullOrEmpty(estado) || pedido.GetProperty("lineas").GetArrayLength() == 0)
            throw new InvalidDataException("La respuesta de la API no corresponde al pedido solicitado.");
        using var db = Abrir();
        using var tx = db.BeginTransaction();
        using var cmd = Comando(db, tx, """
            INSERT INTO PedidoQrLocal(Id,Version,Estado,Datos)
            SELECT $id,$version,$estado,$datos
            WHERE EXISTS (SELECT 1 FROM OrigenPedidosQr WHERE EmpresaId=$e AND SucursalId=$s AND DispositivoId=$d)
            ON CONFLICT(Id) DO UPDATE SET Version=excluded.Version,Estado=excluded.Estado,
                Datos=excluded.Datos,ActualizadoUtc=CURRENT_TIMESTAMP
            WHERE excluded.Version>PedidoQrLocal.Version
            """);
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$version", version);
        cmd.Parameters.AddWithValue("$estado", estado);
        cmd.Parameters.AddWithValue("$datos", pedido.GetRawText());
        cmd.ExecuteNonQuery();
        using var comprobacion = Comando(db, tx, """
            SELECT 1 FROM PedidoQrLocal WHERE Id=$id AND Version>=$version
              AND EXISTS (SELECT 1 FROM OrigenPedidosQr WHERE EmpresaId=$e AND SucursalId=$s AND DispositivoId=$d)
            """);
        comprobacion.Parameters.AddWithValue("$id", id.ToString());
        comprobacion.Parameters.AddWithValue("$version", version);
        if (comprobacion.ExecuteScalar() is null) throw new InvalidDataException("Falta la copia local del pedido.");
        if (resultado is not null)
        {
            using var resolver = Comando(db, tx, """
                UPDATE DecisionQrPendiente SET Resultado=$resultado,ResueltaUtc=CURRENT_TIMESTAMP
                WHERE PedidoId=$id AND Resultado='pendiente'
                """);
            resolver.Parameters.AddWithValue("$resultado", resultado);
            resolver.Parameters.AddWithValue("$id", id.ToString());
            resolver.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
