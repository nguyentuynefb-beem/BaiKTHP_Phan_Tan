using DocApproval.Contracts;
using DocApproval.NotificationService.Data;
using DocApproval.NotificationService.Endpoints;
using DocApproval.NotificationService.Messaging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("NotificationDb");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Missing configuration 'ConnectionStrings:NotificationDb'. Configure it via appsettings.Development.json or environment variable ConnectionStrings__NotificationDb.");
}

builder.Services.AddDbContext<NotificationDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<INotificationDispatcher, LoggingNotificationDispatcher>();
builder.Services.AddScoped<NotificationProcessor>();

if (builder.Configuration.GetValue("Consumer:Enabled", true))
{
    builder.Services.AddHostedService<DocumentEventConsumerService>();
}

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    if (app.Configuration.GetValue("Database:AutoMigrateOnStartup", true))
    {
        await ApplyMigrationsAsync(app);
    }
}

app.MapGet("/", (IConfiguration config) => Results.Ok(new
{
    service = "DocApproval.NotificationService",
    status = "running",
    database = "notification_db",
    rabbitmq = new
    {
        host = config["RabbitMq:Host"],
        port = config.GetValue("RabbitMq:Port", 5672),
        queue = RabbitMqConstants.MainQueue
    },
    endpoints = new[]
    {
        "GET /notifications?userId=&documentId=&limit="
    }
}));

app.MapNotificationEndpoints();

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
            var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            await db.Database.MigrateAsync();
            logger.LogInformation("Applied EF Core migrations for NotificationDb successfully.");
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
