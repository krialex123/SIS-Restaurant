using System;
using System.Globalization;
using System.IO;
using System.Text;
using PosCafeteria.Dominio.Contratos;

namespace PosCafeteria.Infraestructura.Servicios;

// Únicamente persiste el GUID y el usuario de una operación en tránsito.
// El comprobante, el pago y sus importes se recuperan siempre desde SQLite.
public sealed class RegistroCobroPendienteArchivo : IRegistroCobroPendiente, IDisposable
{
    private readonly string _archivo;
    private readonly FileStream _exclusividad;

    public RegistroCobroPendienteArchivo(string rutaDb)
    {
        _archivo = Path.GetFullPath(rutaDb) + ".cobro-pendiente";
        // Una instancia WPF por base local. No se permite resolver una ausencia
        // mientras otra instancia de este POS podría estar enviando ese cobro.
        _exclusividad = new FileStream(_archivo + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public OperacionCobroPendiente? Leer()
    {
        // No usar File.Exists: oculta errores de acceso y permitiría otro cobro.
        string texto;
        try
        {
            texto = File.ReadAllText(_archivo, Encoding.UTF8);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        var partes = texto.Trim().Split('|');
        if (partes.Length != 2 || !Guid.TryParseExact(partes[0], "D", out var id) || id == Guid.Empty ||
            !int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out int usuario) || usuario <= 0)
            throw new InvalidDataException("Registro de cobro pendiente inválido. No se autoriza otro cobro.");
        return new OperacionCobroPendiente(id, usuario);
    }

    public void Guardar(OperacionCobroPendiente operacion)
    {
        ArgumentNullException.ThrowIfNull(operacion);
        if (operacion.OperacionId == Guid.Empty || operacion.UsuarioId <= 0 || Leer() is not null)
            throw new InvalidOperationException("Existe un cobro pendiente o el identificador es inválido.");
        string temporal = _archivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporal, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] datos = Encoding.UTF8.GetBytes($"{operacion.OperacionId:D}|{operacion.UsuarioId.ToString(CultureInfo.InvariantCulture)}");
                stream.Write(datos);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporal, _archivo, overwrite: false);
        }
        finally
        {
            if (File.Exists(temporal)) File.Delete(temporal);
        }
    }

    public void Eliminar(OperacionCobroPendiente operacion)
    {
        if (Leer() != operacion)
            throw new InvalidOperationException("No coincide la operación pendiente.");
        File.Delete(_archivo);
    }

    public void Dispose() => _exclusividad.Dispose();
}
