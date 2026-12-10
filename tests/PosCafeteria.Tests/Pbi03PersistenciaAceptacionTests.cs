using System;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

namespace PosCafeteria.Tests;

public class Pbi03PersistenciaAceptacionTests : IDisposable
{
    private readonly string _carpeta;
    private readonly string _rutaDb;

    public Pbi03PersistenciaAceptacionTests()
    {
        // Base de datos independiente para cada prueba.
        _carpeta = Path.Combine(
            Path.GetTempPath(),
            "PosCafeteriaAceptacion",
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(_carpeta);

        _rutaDb = Path.Combine(_carpeta, "aceptacion.db");

        using var contexto = CrearContexto();

        // Aplicamos las migraciones reales del proyecto.
        contexto.Database.Migrate();
    }

    private CafeteriaDbContext CrearContexto()
    {
        return ConexionSqlite.CrearContexto(
            rutaArchivo: _rutaDb,
            cargarDemo: false);
    }

    private (int CategoriaId, int ProductoId) GuardarCatalogo()
    {
        using var contexto = CrearContexto();

        var categoria = new Categoria("Bebidas");

        contexto.Categorias.Add(categoria);
        contexto.SaveChanges();

        var producto = new Producto(
            nombre: "Agua",
            precio: 3.00m,
            categoriaId: categoria.Id);

        contexto.Productos.Add(producto);
        contexto.SaveChanges();

        return (categoria.Id, producto.Id);
    }

    // CA-01
    [Fact]
    public void RegistrarProductoConCategoria_ConservaDatosTrasReinicio()
    {
        // DADO: una categoria y un producto registrados.
        var (categoriaId, productoId) = GuardarCatalogo();

        // CUANDO: se abre un nuevo contexto.
        using var contexto = CrearContexto();

        var categoria = contexto.Categorias
            .Single(c => c.Id == categoriaId);

        var producto = contexto.Productos
            .Single(p => p.Id == productoId);

        // ENTONCES: se recuperan los datos registrados.
        Assert.Equal("Bebidas", categoria.Nombre);
        Assert.Equal(productoId, producto.Id);
        Assert.Equal("Agua", producto.Nombre);
        Assert.Equal(3.00m, producto.Precio);
        Assert.Equal<int?>(categoriaId, producto.CategoriaId);
        Assert.Equal(0, producto.Stock);
        Assert.True(producto.Activo);
        Assert.True(categoria.Activa);
    }

    // CA-02
    [Fact]
    public void ActualizarProducto_ConservaNombreYPrecioTrasReinicio()
    {
        // DADO: un producto registrado.
        var (categoriaId, productoId) = GuardarCatalogo();

        // CUANDO: se modifica su nombre y precio.
        using (var contexto = CrearContexto())
        {
            var producto = contexto.Productos
                .Single(p => p.Id == productoId);

            producto.Nombre = "Agua mineral";
            producto.Precio = 4.50m;

            contexto.SaveChanges();
        }

        // ENTONCES: los cambios permanecen guardados.
        using var verificacion = CrearContexto();

        var actualizado = verificacion.Productos
            .Single(p => p.Id == productoId);

        Assert.Equal(productoId, actualizado.Id);
        Assert.Equal("Agua mineral", actualizado.Nombre);
        Assert.Equal(4.50m, actualizado.Precio);
        Assert.Equal<int?>(categoriaId, actualizado.CategoriaId);
        Assert.Equal(0, actualizado.Stock);
    }

    // CA-03
    [Fact]
    public void DesactivarYReactivarProducto_ConservaRegistroYEstado()
    {
        // DADO: un producto activo.
        var (_, productoId) = GuardarCatalogo();

        // CUANDO: se desactiva el producto.
        using (var contexto = CrearContexto())
        {
            var producto = contexto.Productos
                .Single(p => p.Id == productoId);

            producto.Activo = false;

            contexto.SaveChanges();
        }

        // ENTONCES: permanece registrado como inactivo.
        using (var contexto = CrearContexto())
        {
            var producto = contexto.Productos
                .Single(p => p.Id == productoId);

            Assert.False(producto.Activo);
            Assert.Equal("Agua", producto.Nombre);
            Assert.Equal(3.00m, producto.Precio);

            // CUANDO: se reactiva el producto.
            producto.Activo = true;

            contexto.SaveChanges();
        }

        // ENTONCES: recupera su estado activo.
        using var verificacion = CrearContexto();

        var reactivado = verificacion.Productos
            .Single(p => p.Id == productoId);

        Assert.True(reactivado.Activo);
        Assert.Equal(productoId, reactivado.Id);
        Assert.Single(verificacion.Productos);
    }

    // CA-04
    [Fact]
    public void DesactivarCategoria_ConservaProductosYRelaciones()
    {
        // DADO: una categoria con un producto asociado.
        var (categoriaId, productoId) = GuardarCatalogo();

        // CUANDO: se desactiva la categoria.
        using (var contexto = CrearContexto())
        {
            var categoria = contexto.Categorias
                .Single(c => c.Id == categoriaId);

            categoria.Activa = false;

            contexto.SaveChanges();
        }

        // ENTONCES: se conservan los registros y relaciones.
        using var verificacion = CrearContexto();

        var categoriaGuardada = verificacion.Categorias
            .Single(c => c.Id == categoriaId);

        var productoGuardado = verificacion.Productos
            .Single(p => p.Id == productoId);

        Assert.False(categoriaGuardada.Activa);
        Assert.Equal<int?>(
            categoriaId,
            productoGuardado.CategoriaId);

        Assert.Equal("Agua", productoGuardado.Nombre);
        Assert.Single(verificacion.Categorias);
        Assert.Single(verificacion.Productos);
    }

    // CA-05
    [Fact]
    public void RegistrarProductoConCategoriaInexistente_RechazaOperacion()
    {
        // DADO: un identificador de categoria inexistente.
        using (var contexto = CrearContexto())
        {
            var producto = new Producto(
                nombre: "Agua",
                precio: 3.00m,
                categoriaId: int.MaxValue);

            contexto.Productos.Add(producto);

            // CUANDO: se intenta guardar el producto.
            var error = Assert.Throws<DbUpdateException>(
                () => contexto.SaveChanges());

            // ENTONCES: SQLite rechaza la clave foranea.
            var errorSqlite =
                Assert.IsType<SqliteException>(
                    error.InnerException);

            Assert.Equal(19, errorSqlite.SqliteErrorCode);
            Assert.Equal(787, errorSqlite.SqliteExtendedErrorCode);
        }

        // No se guardan registros invalidos.
        using var verificacion = CrearContexto();

        Assert.Empty(verificacion.Productos);
    }

    // CA-06
    [Fact]
    public void EliminarCategoriaReferenciada_RechazaOperacion()
    {
        // DADO: una categoria con un producto asociado.
        var (categoriaId, productoId) = GuardarCatalogo();

        // CUANDO: se intenta eliminar la categoria.
        using (var contexto = CrearContexto())
        {
            var categoria = contexto.Categorias
                .Single(c => c.Id == categoriaId);

            contexto.Categorias.Remove(categoria);

            // ENTONCES: SQLite rechaza la eliminacion.
            var error = Assert.Throws<DbUpdateException>(
                () => contexto.SaveChanges());

            var errorSqlite =
                Assert.IsType<SqliteException>(
                    error.InnerException);

            Assert.Equal(19, errorSqlite.SqliteErrorCode);

            // SQLite puede utilizar un trigger interno para ON DELETE RESTRICT.
            Assert.Contains(
                errorSqlite.SqliteExtendedErrorCode,
                new[] { 787, 1811 });

            Assert.Contains(
                "FOREIGN KEY constraint failed",
                errorSqlite.Message);
        }

        // Se conservan los datos existentes.
        using var verificacion = CrearContexto();

        Assert.True(verificacion.Categorias
            .Any(c => c.Id == categoriaId));

        Assert.True(verificacion.Productos
            .Any(p => p.Id == productoId
                && p.CategoriaId == categoriaId));
    }

    public void Dispose()
    {
        // Eliminar exclusivamente los datos temporales.
        if (Directory.Exists(_carpeta))
        {
            Directory.Delete(_carpeta, recursive: true);
        }
    }
}
