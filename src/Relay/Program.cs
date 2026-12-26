// EN: Start Relay using the same composition root as the integration tests.
// UZ: Relay ni integratsiya testlaridagi yig'ish nuqtasi orqali ishga tushiramiz.
using Relay.Hosting;

var settings = Settings.FromEnvironment();
await using var app = RelayApp.Build(settings);

// EN: Print the bound address separately from structured event logs.
// UZ: Tinglanadigan manzilni tuzilgan hodisa jurnalidan alohida chiqaramiz.
Console.Error.WriteLine($"Relay dashboard  {settings.Url}");
await app.RunAsync();
