using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;

var clave = Environment.GetEnvironmentVariable("MYSQL_PASSWORD")
    ?? throw new InvalidOperationException("Ejecutar mediante Docker Compose.");
var cadena = new MySqlConnectionStringBuilder
{
    Server = "mysql-prueba", Database = "sis_prueba", UserID = "prueba", Password = clave
};
var opciones = new DbContextOptionsBuilder<Central>()
    .UseMySQL(cadena.ConnectionString).Options;
await using var lectura = new Central(opciones);
await lectura.Database.EnsureCreatedAsync();

var id = Guid.NewGuid().ToString("D");
var local = Guid.NewGuid().ToString("D");
var otro = Guid.NewGuid().ToString("D");

async Task<bool> Recibir(string restaurante, bool revertir = false)
{
    await using var db = new Central(opciones);
    await using var tx = await db.Database.BeginTransactionAsync();
    db.Inbox.Add(new Recepcion { Restaurante = restaurante, Operacion = id });
    try
    {
        await db.SaveChangesAsync();
    }
    catch (DbUpdateException e) when (e.InnerException is MySqlException { Number: 1062 })
    {
        await tx.RollbackAsync();
        return false;
    }
    db.Ventas.Add(new Venta { Restaurante = restaurante, Total = 19.95m });
    await db.SaveChangesAsync();
    if (revertir)
    {
        await tx.RollbackAsync();
        return false;
    }
    await tx.CommitAsync();
    return true;
}

async Task Verificar(string restaurante, int esperado)
{
    var recibos = await lectura.Inbox.CountAsync(x =>
        x.Restaurante == restaurante && x.Operacion == id);
    var ventas = await lectura.Ventas.Where(x => x.Restaurante == restaurante)
        .Select(x => x.Total).ToListAsync();
    if (recibos != esperado || ventas.Count != esperado || ventas.Any(v => v != 19.95m))
        throw new InvalidOperationException("Resultado inconsistente en MySQL.");
}

await Recibir(local, revertir: true);
await Verificar(local, 0);
Console.WriteLine("OK: reversión de venta e Inbox.");
if (!await Recibir(local) || await Recibir(local))
    throw new InvalidOperationException("Falló el control de reintentos.");
await Verificar(local, 1);
Console.WriteLine("OK: una venta de 19.95 tras dos envíos.");
if (!await Recibir(otro)) throw new InvalidOperationException("Conflicto entre locales.");
await Verificar(otro, 1);
await Verificar(local, 1);
Console.WriteLine("OK: misma operación en dos restaurantes independientes.");

sealed class Central(DbContextOptions<Central> opciones) : DbContext(opciones)
{
    public DbSet<Recepcion> Inbox => Set<Recepcion>();
    public DbSet<Venta> Ventas => Set<Venta>();
    protected override void OnModelCreating(ModelBuilder modelo)
    {
        var inbox = modelo.Entity<Recepcion>();
        inbox.HasKey(x => new { x.Restaurante, x.Operacion });
        inbox.Property(x => x.Restaurante).HasMaxLength(36);
        inbox.Property(x => x.Operacion).HasMaxLength(36);
        modelo.Entity<Venta>().Property(x => x.Total).HasPrecision(18, 2);
    }
}

sealed class Recepcion
{
    public required string Restaurante { get; init; }
    public required string Operacion { get; init; }
}

sealed class Venta
{
    public int Id { get; set; }
    public required string Restaurante { get; init; }
    public decimal Total { get; init; }
}
