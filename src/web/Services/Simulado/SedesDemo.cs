namespace SisRestaurant.Web.Services;

/// <summary>Sede ficticia con su propia carta (precios y disponibilidad por local).</summary>
public sealed record SedeDemo(Guid Id, string Nombre, string ArchivoCarta);

/// <summary>
/// SIMULADO. Dos sedes de la misma empresa, como en el ejemplo de la guía (mesa 5 en Centro y en Norte,
/// mismo plato con precio distinto). Ids ficticios: no corresponden a la base de datos.
/// </summary>
public static class SedesDemo
{
    public static readonly SedeDemo Centro = new(
        Guid.Parse("5ede0000-0000-4000-8000-000000000001"), "Sede Centro", "demo/carta-demo.json");

    public static readonly SedeDemo Norte = new(
        Guid.Parse("5ede0000-0000-4000-8000-000000000002"), "Sede Norte", "demo/carta-demo-norte.json");

    public static IReadOnlyList<SedeDemo> Todas { get; } = [Centro, Norte];

    public static SedeDemo? Buscar(Guid sucursalId) => Todas.FirstOrDefault(s => s.Id == sucursalId);
}
