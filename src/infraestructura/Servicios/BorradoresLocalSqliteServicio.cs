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

public sealed class BorradoresLocalSqliteServicio : IBorradoresLocalServicio
{
    private readonly string _ruta;
    private readonly AutenticacionServicio _auth;
    public BorradoresLocalSqliteServicio(string ruta, AutenticacionServicio auth) { _ruta = ruta; _auth = auth; }
    private async Task<bool> Autorizado(CafeteriaDbContext ctx, SesionUsuarioDto s) => _auth.SesionActiva(s) &&
        await ctx.Usuarios.AnyAsync(u => u.Id == s.UsuarioId && u.Activo && (u.Rol == RolUsuario.Cajero || u.Rol == RolUsuario.Administrador));
    private static bool ErrorEsperado(Exception ex) => ex is SqliteException or DbUpdateException or InvalidOperationException or ArgumentException or OverflowException or System.IO.IOException;
    private static ResultadoOperacion<T> Fallo<T>(string mensaje, string codigo = CodigosErrorPos.Validacion) => ResultadoOperacion<T>.Fallo(codigo, mensaje);

    public async Task<ResultadoOperacion<int>> GuardarAsync(int? id, int? clienteId, bool paraLlevar, IReadOnlyList<LineaCobroLocal> lineas, SesionUsuarioDto sesion)
    {
        if (lineas == null || lineas.Count == 0 || lineas.Any(l => l.Cantidad <= 0 || l.ProductoId <= 0 || l.PrecioMostrado <= 0) || lineas.Select(l => l.ProductoId).Distinct().Count() != lineas.Count)
            return Fallo<int>("Agregue productos válidos al pedido.");
        try
        {
            await using var ctx = ConexionSqlite.CrearContexto(_ruta);
            await using var tx = await ctx.Database.BeginTransactionAsync();
            if (!await Autorizado(ctx, sesion)) return Fallo<int>("Sesión no autorizada.", CodigosErrorPos.NoAutorizado);
            if (clienteId.HasValue && !await ctx.Clientes.AnyAsync(c => c.Id == clienteId.Value)) return Fallo<int>("Cliente inexistente.");
            var ids = lineas.Select(l => l.ProductoId).ToArray();
            var productos = await ctx.Productos.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            foreach (var l in lineas)
                if (!productos.TryGetValue(l.ProductoId, out var p) || !p.Activo || p.Precio != l.PrecioMostrado || p.Stock < l.Cantidad)
                    return Fallo<int>("Producto, precio o stock cambió. Revise el carrito.");
            Venta venta;
            if (id.HasValue)
            {
                var anterior = await ctx.Ventas.Include(v => v.Detalles).SingleOrDefaultAsync(v => v.Id == id.Value && v.UsuarioId == sesion.UsuarioId && v.Estado == EstadoVenta.Borrador && !EF.Property<bool>(v, "EsHistorica"));
                if (anterior is null) return Fallo<int>("Borrador no disponible.", CodigosErrorPos.NoEncontrado);
                venta = anterior;
                if (venta.Descuento != 0m) return Fallo<int>("Borrador con descuento no compatible.");
                foreach (var d in venta.Detalles.ToArray()) { venta.QuitarDetalle(d.ProductoId, d.Observacion); ctx.Remove(d); }
                await ctx.SaveChangesAsync();
                venta.ConfigurarModalidad(paraLlevar ? ModalidadVenta.ParaLlevar : ModalidadVenta.Local);
            }
            else
            {
                venta = new Venta(sesion.UsuarioId, paraLlevar ? ModalidadVenta.ParaLlevar : ModalidadVenta.Local);
                ctx.Ventas.Add(venta);
            }
            venta.AsignarCliente(clienteId);
            foreach (var l in lineas) venta.AgregarProducto(productos[l.ProductoId], l.Cantidad);
            await ctx.SaveChangesAsync();
            await tx.CommitAsync();
            return ResultadoOperacion<int>.Ok(venta.Id);
        }
        catch (Exception ex) when (ErrorEsperado(ex)) { return Fallo<int>("No se pudo guardar el pedido. Consulte los borradores antes de reintentar.", CodigosErrorPos.EstadoInvalido); }
    }

    public async Task<ResultadoOperacion<IReadOnlyList<BorradorLocalDto>>> ListarAsync(SesionUsuarioDto sesion)
    {
        try
        {
            await using var ctx = ConexionSqlite.CrearContexto(_ruta);
            if (!await Autorizado(ctx, sesion)) return Fallo<IReadOnlyList<BorradorLocalDto>>("Sesión no autorizada.", CodigosErrorPos.NoAutorizado);
            var ventas = await ctx.Ventas.AsNoTracking().Include(v => v.Detalles).Where(v => v.UsuarioId == sesion.UsuarioId && v.Estado == EstadoVenta.Borrador && !EF.Property<bool>(v, "EsHistorica")).OrderBy(v => v.Id).ToListAsync();
            var clientes = await ctx.Clientes.AsNoTracking().ToDictionaryAsync(c => c.Id);
            var lista = new List<BorradorLocalDto>();
            foreach (var v in ventas)
            {
                Cliente? c = v.ClienteId.HasValue ? clientes.GetValueOrDefault(v.ClienteId.Value) : null;
                // No interpretar borradores ajenos al flujo WPF con observaciones/descuentos como equivalentes.
                if (v.Descuento != 0 || v.Detalles.Any(d => d.Observacion != null) || v.Detalles.Select(d => d.ProductoId).Distinct().Count() != v.Detalles.Count || v.NumeroMesa.HasValue || (v.ClienteId.HasValue && (c == null || c.TipoDocumento != TipoDocumentoCliente.Dni))) continue;
                lista.Add(new BorradorLocalDto(new BorradorDto(v.Id, v.ClienteId, c?.Nombre, v.Modalidad == ModalidadVenta.ParaLlevar, null, v.Total,
                    v.Detalles.Select(d => new LineaBorradorDto(d.ProductoId, d.NombreProducto, d.Cantidad, d.PrecioUnitario, d.Subtotal, d.Observacion)).ToArray(), v.Fecha), c?.NumeroDocumento, c?.Telefono));
            }
            return ResultadoOperacion<IReadOnlyList<BorradorLocalDto>>.Ok(lista);
        }
        catch (Exception ex) when (ErrorEsperado(ex)) { return Fallo<IReadOnlyList<BorradorLocalDto>>("No se pudieron recuperar pedidos.", CodigosErrorPos.EstadoInvalido); }
    }

    public async Task<ResultadoOperacion> DescartarAsync(int id, SesionUsuarioDto sesion)
    {
        try
        {
            await using var ctx = ConexionSqlite.CrearContexto(_ruta);
            await using var tx = await ctx.Database.BeginTransactionAsync();
            if (!await Autorizado(ctx, sesion)) return ResultadoOperacion.Fallo(CodigosErrorPos.NoAutorizado, "Sesión no autorizada.");
            var v = await ctx.Ventas.Include(x => x.Detalles).SingleOrDefaultAsync(x => x.Id == id && x.UsuarioId == sesion.UsuarioId && x.Estado == EstadoVenta.Borrador && !EF.Property<bool>(x, "EsHistorica"));
            if (v == null) return ResultadoOperacion.Fallo(CodigosErrorPos.NoEncontrado, "Borrador no disponible.");
            ctx.Ventas.Remove(v);
            await ctx.SaveChangesAsync();
            await tx.CommitAsync();
            return ResultadoOperacion.Ok();
        }
        catch (Exception ex) when (ErrorEsperado(ex)) { return ResultadoOperacion.Fallo(CodigosErrorPos.EstadoInvalido, "No se pudo descartar el borrador."); }
    }
}
