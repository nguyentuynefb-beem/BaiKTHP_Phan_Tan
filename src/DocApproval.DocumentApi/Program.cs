using DocApproval.DocumentApi.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DocumentDb");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Missing configuration 'ConnectionStrings:DocumentDb'. Configure it via appsettings.Development.json or environment variable ConnectionStrings__DocumentDb.");
}

builder.Services.AddDbContext<DocumentDbContext>(options =>
    options.UseNpgsql(connectionString));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await ApplyMigrationsAsync(app);
}

app.MapGet("/", () => Results.Ok(new
{
    service = "DocApproval.DocumentApi",
    status = "running",
    database = "document_db"
}));

app.Run();

static async Task ApplyMigrationsAsync(WebApplication app)
{
    const int maxAttempts = 5;
    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseMigration");

    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DocumentDbContext>();
            await db.Database.MigrateAsync();
            logger.LogInformation("Applied EF Core migrations for DocumentDb successfully.");
            return;
        }
        catch (Exception ex) when (attempt < maxAttempts)
        {
            var delay = TimeSpan.FromSeconds(attempt * 2);
            logger.LogWarning(ex, "Database migration attempt {Attempt}/{MaxAttempts} failed. Retrying in {Delay}s.", attempt, maxAttempts, delay.TotalSeconds);
            await Task.Delay(delay);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Database migration failed after {MaxAttempts} attempts. Verify PostgreSQL is running.", maxAttempts);
            throw;
        }
    }
}
