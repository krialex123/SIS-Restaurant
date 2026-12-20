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
builder.Services.AddDataProtection();

// Monitoreo del servicio.
builder.Services.AddHealthChecks();

var origenes = builder.Configuration.GetSection("Web:Origenes").Get<string[]>()
    ?? (builder.Environment.IsDevelopment() ? new[] { "http://localhost:5080" } : Array.Empty<string>());
builder.Services.AddCors(cors => cors.AddPolicy("CartaWeb", politica =>
{
    if (origenes.Length > 0 && !origenes.Contains("*"))
        politica.WithOrigins(origenes)
            .WithMethods("GET", "POST")
            .WithHeaders("Content-Type", "Authorization", "Idempotency-Key")
            .WithExposedHeaders("Location", "Retry-After");
}));

builder.AgregarLimitesPublicos();
var app = builder.Build();
if (app.Configuration.GetValue<bool>("Carta:Publicar"))
{
    if (!app.Environment.IsProduction() || string.IsNullOrWhiteSpace(central) ||
        !app.Configuration.GetValue<bool>("Pedidos:Habilitados") || app.Configuration.GetValue<bool>("Pos:Habilitado") ||
        !app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists)
        throw new InvalidOperationException("La carta pública requiere Production, MySQL, pedidos, web publicada y POS deshabilitado.");

    app.Use(async (http, siguiente) =>
    {
        if (!http.Request.IsHttps)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        http.Response.Headers["X-Frame-Options"] = "DENY";
        var ruta = http.Request.Path;
        if (ruta.StartsWithSegments("/api") && !ruta.StartsWithSegments("/api/v1/public"))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (!ruta.StartsWithSegments("/api") && !ruta.StartsWithSegments("/health") &&
            (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)) &&
            !Path.HasExtension(ruta.Value))
            http.Request.Path = "/index.html";

        await siguiente();
    });
    var tipos = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
    tipos.Mappings[".wasm"] = "application/wasm";
    tipos.Mappings[".dat"] = "application/octet-stream";
    tipos.Mappings[".blat"] = "application/octet-stream";
    tipos.Mappings[".webcil"] = "application/octet-stream";
    tipos.Mappings[".mjs"] = "text/javascript";
    app.UseStaticFiles(new StaticFileOptions
    {
        ContentTypeProvider = tipos,
        OnPrepareResponse = contexto => contexto.Context.Response.Headers.CacheControl = "no-cache"
    });
}
app.UseRouting();
app.UseWhen(http => http.Request.Path.StartsWithSegments("/api/v1/public"),
    rama => rama.UseCors("CartaWeb"));
app.UseRateLimiter();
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
