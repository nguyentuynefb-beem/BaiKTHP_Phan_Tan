using DocApproval.Contracts;
using DocApproval.NotificationService.Data;
using Microsoft.EntityFrameworkCore;

namespace DocApproval.NotificationService.Endpoints;

public static class NotificationEndpoints
{
    public static RouteGroupBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/notifications")
            .WithTags("Notifications");

        group.MapGet("/", GetNotificationsAsync)
            .WithName("GetNotifications")
            .Produces<IReadOnlyList<NotificationDto>>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest);

        return group;
    }

    private static async Task<IResult> GetNotificationsAsync(
        string? userId,
        string? documentId,
        int? limit,
        NotificationDbContext db,
        CancellationToken cancellationToken)
    {
        var query = db.Notifications.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(userId))
        {
            var normalizedUser = userId.Trim().ToLowerInvariant();
            query = query.Where(n => n.RecipientId.ToLower() == normalizedUser);
        }

        if (!string.IsNullOrWhiteSpace(documentId))
        {
            if (!Guid.TryParse(documentId.Trim(), out var parsedDocumentId))
            {
                return Results.BadRequest(new ApiError(
                    "INVALID_DOCUMENT_ID",
                    $"Query parameter 'documentId' ('{documentId}') is not a valid GUID."));
            }

            query = query.Where(n => n.DocumentId == parsedDocumentId);
        }

        var take = Math.Clamp(limit ?? 50, 1, 200);

        var items = await query
            .OrderByDescending(n => n.CreatedAt)
            .Take(take)
            .Select(n => new NotificationDto(
                n.Id,
                n.EventId,
                n.DocumentId,
                n.DocumentTitle,
                n.EventType,
                n.NewStatus,
                n.RecipientId,
                n.Message,
                n.ActorId,
                n.CorrelationId,
                n.CreatedAt))
            .ToListAsync(cancellationToken);

        return Results.Ok(items);
    }
}
