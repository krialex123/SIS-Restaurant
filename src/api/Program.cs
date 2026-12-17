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
    app.MapDemoEndpoints();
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
