using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using SisRestaurant.Api.Datos;

var cadena = Environment.GetEnvironmentVariable("ConnectionStrings__Central");
var opciones = new DbContextOptionsBuilder<CentralDbContext>()
    .UseMySQL(cadena ?? "Server=localhost;Database=sis_prueba").Options;
await using var db = new CentralDbContext(opciones);
var empresa = Guid.Parse("38b2ebbc-9f63-572d-9b8d-e9466c703ee5");
var cusco = Guid.Parse("8a6e3396-bc1b-5318-b839-8271de4df195");
var segunda = Guid.Parse("2fbd1143-92e5-57d4-9ff3-0b71eda4c336");
var ajena = Guid.Parse("20acdf1e-6fcd-5de8-96c6-6d0f9fcbd65e");
if (args.Contains("--solo-modelo"))
{
    Console.WriteLine(db.Set<ArticuloCarta>().Where(x => x.EmpresaId == empresa && x.SucursalId == cusco).ToQueryString());
    return;
}
if (string.IsNullOrWhiteSpace(cadena) || new MySqlConnectionStringBuilder(cadena).Database != "sis_prueba")
    throw new InvalidOperationException("Usar solo sis_prueba.");
var a = (await db.LeerCartaAsync(empresa, cusco)).Single();
var b = (await db.LeerCartaAsync(empresa, segunda)).Single();
if (a.Precio != 25m || !a.Disponible || b.Precio != 22m || b.Disponible ||
    a.ProductoId != b.ProductoId || (await db.LeerCartaAsync(ajena, cusco)).Count != 0)
    throw new InvalidOperationException("Error de aislamiento de la carta.");
Console.WriteLine("OK EF Core: precios por sucursal y filtro de empresa.");
