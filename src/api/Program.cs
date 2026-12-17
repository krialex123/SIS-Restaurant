using Microsoft.EntityFrameworkCore;
using SisRestaurant.Api.Datos;
using SisRestaurant.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

var central = builder.Configuration.GetConnectionString("Central");
if (!string.IsNullOrWhiteSpace(central))
{
    builder.Services.AddDbContext<CentralDbContext>(opciones => opciones.UseMySQL(central));
}

// Documentación de la API.
builder.Services.AddOpenApi();

// Monitoreo del servicio.
builder.Services.AddHealthChecks();

var app = builder.Build();
var pos = !string.IsNullOrWhiteSpace(central) && app.Configuration.GetValue<bool>("Pos:Habilitado");

app.Use(async (http, siguiente) =>
{
    try
    {
        await siguiente();
    }
    catch (MySql.Data.MySqlClient.MySqlException error) when
        (!http.Response.HasStarted && (error.IsTransient || error.Number is 0 or 1042 or 2002 or 2003 or 2006 or 2013))
    {
        app.Logger.LogWarning("Central no disponible. Código {Codigo}, solicitud {Id}", error.Number, http.TraceIdentifier);
        http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        http.Response.Headers.CacheControl = "no-store";
        await http.Response.WriteAsJsonAsync(new { codigo = "central_no_disponible", correlacion = http.TraceIdentifier });
    }
});

if (pos) app.MapPosEndpoints();

if (!string.IsNullOrWhiteSpace(central))
{
    app.MapMesaEndpoints();
    if (app.Configuration.GetValue<bool>("Pedidos:Habilitados"))
        app.MapPedidoEndpoints();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    // Datos ficticios exclusivamente para desarrollo.
    app.MapDemoEndpoints(incluirPos: !pos);
}

// Estado general de la API.
app.MapGet("/health", () => Results.Ok(new
{
    servicio = "SIS-Restaurant API",
    estado = "Operativo",
    version = "0.1.0",
    fechaUtc = DateTime.UtcNow
}))
.WithName("HealthCheck")
.WithTags("Sistema");

// Monitoreo del servidor.
app.MapHealthChecks("/health/live");

app.Run();

// Preparación para pruebas de integración.
public partial class Program { }
