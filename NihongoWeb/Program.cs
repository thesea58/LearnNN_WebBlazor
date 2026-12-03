using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using NihongoWeb;
using NihongoWeb.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<BrowserDbStore>();

builder.Services.AddScoped<KanjiService>();
builder.Services.AddScoped<IKanjiService>(sp => sp.GetRequiredService<KanjiService>());

builder.Services.AddScoped<IKanjiStrokeService, KanjiStrokeService>();

builder.Services.AddScoped<JlptService>();
builder.Services.AddScoped<IJlptService>(sp => sp.GetRequiredService<JlptService>());

await builder.Build().RunAsync();
