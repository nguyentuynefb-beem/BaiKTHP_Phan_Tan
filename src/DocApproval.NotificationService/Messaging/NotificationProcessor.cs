using DocApproval.Contracts;
using DocApproval.NotificationService.Data;
using DocApproval.NotificationService.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DocApproval.NotificationService.Messaging;

public sealed record EventProcessResult(bool IsDuplicate, int CreatedNotifications);

public sealed class NotificationProcessor(
    NotificationDbContext db,
    INotificationDispatcher dispatcher,
    ILogger<NotificationProcessor> logger)
{
    public async Task<EventProcessResult> ProcessAsync(
        DocumentStatusChangedEvent statusEvent,
        CancellationToken cancellationToken = default)
    {
        var correlationId = Truncate(
            string.IsNullOrWhiteSpace(statusEvent.CorrelationId) ? statusEvent.EventId.ToString("N") : statusEvent.CorrelationId.Trim(),
            100);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var alreadyProcessed = await db.ProcessedEvents
            .AsNoTracking()
            .AnyAsync(e => e.EventId == statusEvent.EventId, cancellationToken);

        if (alreadyProcessed)
        {
            logger.LogInformation(
                "Duplicate event {EventId} ({EventType}) skipped (CorrelationId={CorrelationId}).",
                statusEvent.EventId,
                statusEvent.EventType,
                correlationId);

            return new EventProcessResult(IsDuplicate: true, CreatedNotifications: 0);
        }

        var now = DateTimeOffset.UtcNow;
        var recipients = BuildRecipients(statusEvent.CreatedBy, statusEvent.AssignedApproverId);
        var messageText = Truncate(BuildMessage(statusEvent), 1500);
        var title = Truncate(statusEvent.Title.Trim(), 200);
        var eventType = Truncate(statusEvent.EventType.Trim(), 64);
        var actorId = Truncate(statusEvent.ActorId.Trim(), 100);

        db.ProcessedEvents.Add(new ProcessedEvent
        {
            EventId = statusEvent.EventId,
            EventType = eventType,
            CorrelationId = correlationId,
            ProcessedAt = now
        });

        var records = new List<NotificationRecord>(recipients.Count);
        foreach (var recipientId in recipients)
        {
            var record = new NotificationRecord
            {
                Id = Guid.NewGuid(),
                EventId = statusEvent.EventId,
                DocumentId = statusEvent.DocumentId,
                DocumentTitle = title,
                EventType = eventType,
                NewStatus = statusEvent.NewStatus,
                RecipientId = Truncate(recipientId, 100),
                Message = messageText,
                ActorId = actorId,
                CorrelationId = correlationId,
                CreatedAt = now
            };
            records.Add(record);
            db.Notifications.Add(record);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            logger.LogInformation(
                "Concurrent duplicate event {EventId} ({EventType}) detected via primary key constraint (CorrelationId={CorrelationId}).",
                statusEvent.EventId,
                statusEvent.EventType,
                correlationId);

            return new EventProcessResult(IsDuplicate: true, CreatedNotifications: 0);
        }

        var pushMessages = records
            .Select(r => new NotificationMessage(
                NotificationId: r.Id,
                EventId: r.EventId,
                DocumentId: r.DocumentId,
                DocumentTitle: r.DocumentTitle,
                EventType: r.EventType,
                NewStatus: r.NewStatus,
                RecipientId: r.RecipientId,
                Message: r.Message,
                ActorId: r.ActorId,
                CorrelationId: r.CorrelationId,
                CreatedAt: r.CreatedAt))
            .ToList();

        try
        {
            await dispatcher.DispatchAsync(pushMessages, cancellationToken);
        }
        catch (Exception ex)
        {
            // DB persistence already succeeded; realtime dispatch failure must not lose or re-insert notifications.
            logger.LogWarning(
                ex,
                "Notification persisted for Event {EventId}, but realtime dispatch failed (CorrelationId={CorrelationId}).",
                statusEvent.EventId,
                correlationId);
        }

        logger.LogInformation(
            "Processed event {EventId} ({EventType}) for Document {DocumentId}: created {Count} notification(s) (CorrelationId={CorrelationId}).",
            statusEvent.EventId,
            statusEvent.EventType,
            statusEvent.DocumentId,
            records.Count,
            correlationId);

        return new EventProcessResult(IsDuplicate: false, CreatedNotifications: records.Count);
    }

    private static List<string> BuildRecipients(string createdBy, string? assignedApproverId)
    {
        var recipients = new List<string>(2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(createdBy) && seen.Add(createdBy.Trim()))
        {
            recipients.Add(createdBy.Trim());
        }

        if (!string.IsNullOrWhiteSpace(assignedApproverId) && seen.Add(assignedApproverId.Trim()))
        {
            recipients.Add(assignedApproverId.Trim());
        }

        return recipients;
    }

    private static string BuildMessage(DocumentStatusChangedEvent statusEvent)
    {
        var commentSuffix = string.IsNullOrWhiteSpace(statusEvent.Comment)
            ? string.Empty
            : $" Note: {statusEvent.Comment.Trim()}";

        return statusEvent.NewStatus switch
        {
            DocumentStatus.Submitted =>
                $"Document '{statusEvent.Title}' was submitted by {statusEvent.ActorId} for approval by {statusEvent.AssignedApproverId}.{commentSuffix}",
            DocumentStatus.Approved =>
                $"Document '{statusEvent.Title}' was approved by {statusEvent.ActorId}.{commentSuffix}",
            DocumentStatus.Rejected =>
                $"Document '{statusEvent.Title}' was rejected by {statusEvent.ActorId}.{commentSuffix}",
            _ =>
                $"Document '{statusEvent.Title}' changed status from {statusEvent.PreviousStatus} to {statusEvent.NewStatus} by {statusEvent.ActorId}.{commentSuffix}"
        };
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation;

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
