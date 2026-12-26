// EN: Compose the same ASP.NET Core application for production runs and integration tests.
// UZ: Oddiy ishga tushirish va integratsiya testlari uchun bir xil ASP.NET Core dasturini yig'amiz.
using Relay.Api;
using System.Text.Json.Serialization;

namespace Relay.Hosting;

public static class RelayApp
{
    // EN: Configure hosting, middleware and route groups before starting any listeners.
    // UZ: Portlarni ochishdan avval host, oraliq dasturlar va yo'llarni sozlaymiz.
    public static WebApplication Build(Settings settings)
    {
        var web = Path.Combine(settings.Root, "src", "web", "dist");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = settings.Root,
            WebRootPath = Directory.Exists(web) ? web : null
        });
        builder.WebHost.UseUrls(settings.Url);

        // EN: Framework warnings stay visible. JourneyEventLogger owns structured traffic logs.
        // UZ: Platforma ogohlantirishlari ko'rinadi. Trafik jurnalini JourneyEventLogger yuritadi.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole().SetMinimumLevel(LogLevel.Warning);
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddRelay(settings);

        var app = builder.Build();
        if (Directory.Exists(web))
        {
            app.UseDefaultFiles();
            app.UseStaticFiles();
        }

        // EN: Enable upgrades before mapping the live stream. The API also runs without a frontend build.
        // UZ: Jonli oqimdan oldin WebSocket ulanishini yoqamiz. API frontend yig'ilmaganida ham ishlaydi.
        app.UseWebSockets();
        app.MapProxy();
        app.MapJourneys();
        app.MapControls();
        app.MapLogs();
        app.MapSession();
        app.MapTelemetry();
        return app;
    }
}
