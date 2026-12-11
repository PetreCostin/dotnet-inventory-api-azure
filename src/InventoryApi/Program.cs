using System.Text.Json.Serialization;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using InventoryApi.Data;
using InventoryApi.Endpoints;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// The connection string is read when the DbContext is created, so tests (and
// Azure app settings) can override it via configuration.
builder.Services.AddDbContext<InventoryDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("Inventory")
        ?? "Data Source=inventory.db";
    options.UseSqlite(connectionString);
});

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<InventoryDbContext>();

// Azure Monitor / Application Insights: turned on only when Azure provides a connection string.
if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor();
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages(); // empty 4xx responses get an RFC 7807 problem body

await InitializeDatabaseAsync(app);

app.MapOpenApi();
app.MapHealthChecks("/health");
app.MapProductEndpoints();
app.MapReportEndpoints();
app.MapGet("/", () => Results.Redirect("/openapi/v1.json")).ExcludeFromDescription();

app.Run();

static async Task InitializeDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

    // On Azure App Service the database lives under /home, which persists across restarts.
    var dataSource = new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
    var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
    if (!string.IsNullOrEmpty(directory) && dataSource != ":memory:")
    {
        Directory.CreateDirectory(directory);
    }

    await db.Database.EnsureCreatedAsync();
}

/// <summary>Exposed so the integration tests can start the app with WebApplicationFactory.</summary>
public partial class Program
{
}
