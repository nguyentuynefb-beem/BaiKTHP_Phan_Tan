using DocApproval.Contracts;

namespace DocApproval.DocumentApi.Infrastructure;

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const int MaxCorrelationIdLength = 100;

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HttpHeaderConstants.CorrelationId].FirstOrDefault();
        string correlationId;
        if (string.IsNullOrWhiteSpace(incoming))
        {
            correlationId = Guid.NewGuid().ToString("N");
        }
        else
        {
            var trimmed = incoming.Trim();
            correlationId = trimmed.Length > MaxCorrelationIdLength
                ? trimmed[..MaxCorrelationIdLength]
                : trimmed;
        }

        context.Items[HttpHeaderConstants.CorrelationId] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HttpHeaderConstants.CorrelationId] = correlationId;
            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}

public static class CorrelationIdExtensions
{
    public static string GetCorrelationId(this HttpContext context) =>
        context.Items.TryGetValue(HttpHeaderConstants.CorrelationId, out var value) && value is string id && !string.IsNullOrWhiteSpace(id)
            ? id
            : context.TraceIdentifier;
}
