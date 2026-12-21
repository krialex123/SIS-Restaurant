using System;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using PosCafeteria.Dominio;
using PosCafeteria.Infraestructura.Persistencia;
using Xunit;

public sealed class DemoSqliteTests
{
    [Fact]
    public void GeneraBaseAisladaConHistoriaYNoSobrescribe()
    {
        string dir = Directory.CreateTempSubdirectory("sis-demo-").FullName;
        try
        {
            var claves = DatosHistoricosDemo.Crear(dir);
            Assert.Throws<IOException>(() => { DatosHistoricosDemo.Crear(dir); });
            using var db = ConexionSqlite.CrearContexto(Path.Combine(dir, "pos-demo.db"));
            Assert.Empty(db.Database.GetPendingMigrations());
            Assert.Equal(3, db.Usuarios.Count());
            foreach (var u in db.Usuarios.ToList())
                Assert.True(u.Activo && u.VerificarPassword(claves[u.NombreUsuario]));
            Assert.Equal(500, db.Clientes.Count());
            Assert.Equal(4000, db.Ventas.Count());
            Assert.Equal(4000, db.Pagos.Count());
            Assert.Equal(4000, db.Comprobantes.Count());
            Assert.Equal(91, db.Cajas.Count());
            Assert.All(db.Cajas.ToList(), caja =>
            {
                Assert.Equal(EstadoCaja.Cerrada, caja.Estado);
                Assert.True(caja.Diferencia == 0m);
            });
            Assert.Equal(0, db.Productos.Single(p => p.Nombre == "Tallarín saltado").Stock);
            Assert.Equal(30, db.Productos.Single(p => p.Nombre == "Arroz chaufa de pollo").Stock);
        }
        finally { Directory.Delete(dir, true); }
    }
}
