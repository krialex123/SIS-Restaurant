using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using SisRestaurant.Web;
using SisRestaurant.Web.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

// Adaptadores reales o simulados (ver Services/AdaptadoresWeb.cs y wwwroot/appsettings.json).
AdaptadoresWeb.Agregar(builder.Services, builder.Configuration);

builder.Services.AddScoped<ISesionAlmacen, SesionAlmacenNavegador>();
builder.Services.AddScoped<IAlmacenLocal, AlmacenLocalNavegador>();
builder.Services.AddScoped<CarritoState>();
builder.Services.AddScoped<RevalidacionCartaState>();
builder.Services.AddScoped<FiltroCartaState>();
builder.Services.AddScoped<ToastState>();

await builder.Build().RunAsync();
