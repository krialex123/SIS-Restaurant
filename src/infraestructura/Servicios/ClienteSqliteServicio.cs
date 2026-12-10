using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Dominio.Contratos;
using PosCafeteria.Infraestructura.Persistencia;

namespace PosCafeteria.Infraestructura.Servicios;

// Adaptación de ServicioClientes a EF: conserva las validaciones de la entidad y el DTO.
public sealed class ClienteSqliteServicio : IConsultaClienteServicio
{
    private readonly string _ruta;
    public ClienteSqliteServicio(string ruta) => _ruta = ruta;

    private static ClienteDto Mapear(Cliente c) => new(c.Id, c.TipoDocumento.ToString(), c.NumeroDocumento, c.Nombre, c.Telefono, null, null);

    public async Task<ResultadoOperacion<ClienteDto>> BuscarDniAsync(string dni)
    {
        await using var ctx = ConexionSqlite.CrearContexto(_ruta);
        var cliente = await ctx.Clientes.AsNoTracking().SingleOrDefaultAsync(c => c.TipoDocumento == TipoDocumentoCliente.Dni && c.NumeroDocumento == dni);
        return cliente is null
            ? ResultadoOperacion<ClienteDto>.Fallo(CodigosErrorPos.NoEncontrado, "No existe un cliente con ese DNI.")
            : ResultadoOperacion<ClienteDto>.Ok(Mapear(cliente));
    }

    public async Task<ResultadoOperacion<ClienteDto>> GestionarClienteAsync(GestionarClienteRequest request)
    {
        if (request is null || !Enum.TryParse<TipoDocumentoCliente>(request.TipoDocumento, true, out var tipo) || !Enum.IsDefined(tipo))
            return ResultadoOperacion<ClienteDto>.Fallo(CodigosErrorPos.Validacion, "Tipo de documento inválido.");
        if (!string.IsNullOrWhiteSpace(request.Direccion) || !string.IsNullOrWhiteSpace(request.Email))
            return ResultadoOperacion<ClienteDto>.Fallo(CodigosErrorPos.Validacion, "El modelo actual no guarda dirección ni correo.");
        try
        {
            var datos = new Cliente(request.Nombre, tipo, request.NumeroDocumento, request.Telefono);
            await using var ctx = ConexionSqlite.CrearContexto(_ruta);
            if (tipo != TipoDocumentoCliente.Ninguno && await ctx.Clientes.AnyAsync(c => c.Id != (request.ClienteId ?? 0) && c.TipoDocumento == tipo && c.NumeroDocumento == datos.NumeroDocumento))
                return ResultadoOperacion<ClienteDto>.Fallo(CodigosErrorPos.Validacion, "Documento registrado. Busca el cliente antes de editarlo.");
            Cliente cliente = datos;
            if (request.ClienteId is int id)
            {
                var actual = await ctx.Clientes.FindAsync(id);
                if (actual == null) return ResultadoOperacion<ClienteDto>.Fallo(CodigosErrorPos.NoEncontrado, "Cliente no encontrado.");
                actual.Nombre = datos.Nombre;
                actual.TipoDocumento = datos.TipoDocumento;
                actual.NumeroDocumento = datos.NumeroDocumento;
                actual.Telefono = datos.Telefono;
                cliente = actual;
            }
            else ctx.Clientes.Add(cliente);
            await ctx.SaveChangesAsync();
            return ResultadoOperacion<ClienteDto>.Ok(Mapear(cliente));
        }
        catch (ArgumentException ex) { return ResultadoOperacion<ClienteDto>.Fallo(CodigosErrorPos.Validacion, ex.Message); }
        catch (DbUpdateException) { return ResultadoOperacion<ClienteDto>.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo guardar el cliente. Revisa si el documento ya existe."); }
    }
}
