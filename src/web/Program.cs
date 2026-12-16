using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SisRestaurant.Web;
using SisRestaurant.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

// Fase 1: carta simulada (wwwroot/demo). "Modo": "Api" en wwwroot/appsettings.json activa la lectura de la API (solo GET).
if (string.Equals(builder.Configuration["Modo"], "Api", StringComparison.OrdinalIgnoreCase))
{
    var apiBase = builder.Configuration["ApiBaseUrl"] ?? "http://localhost:5205";
    builder.Services.AddScoped<ICatalogoService>(_ => new CatalogoServiceApi(new HttpClient { BaseAddress = new Uri(apiBase) }));
}
else
{
    _ = int.TryParse(builder.Configuration["LatenciaSimuladaMs"], out var milisegundos);
    var latencia = TimeSpan.FromMilliseconds(Math.Max(0, milisegundos));
    builder.Services.AddScoped<ICatalogoService>(sp => new CatalogoServiceSimulado(sp.GetRequiredService<HttpClient>(), latencia));
}

builder.Services.AddScoped<IMesaService, MesaServiceSimulado>();
builder.Services.AddScoped<ISesionAlmacen, SesionAlmacenNavegador>();
builder.Services.AddScoped<MesaState>();
builder.Services.AddScoped<CarritoState>();
builder.Services.AddScoped<FiltroCartaState>();
builder.Services.AddScoped<ToastState>();

await builder.Build().RunAsync();
