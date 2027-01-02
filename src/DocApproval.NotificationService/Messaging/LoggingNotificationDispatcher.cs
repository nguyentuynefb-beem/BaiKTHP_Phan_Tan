using DocApproval.Contracts;

namespace DocApproval.NotificationService.Messaging;

public sealed class LoggingNotificationDispatcher(ILogger<LoggingNotificationDispatcher> logger)
    : INotificationDispatcher
{
    public Task DispatchAsync(
        IReadOnlyList<NotificationMessage> messages,
        CancellationToken cancellationToken = default)
    {
        foreach (var msg in messages)
        {
            logger.LogInformation(
                "Notification queued for Recipient={RecipientId}, Document={DocumentId}, Status={Status}, EventId={EventId}, CorrelationId={CorrelationId}: {Message}",
                msg.RecipientId,
                msg.DocumentId,
                msg.NewStatus,
                msg.EventId,
                msg.CorrelationId,
                msg.Message);
        }

        return Task.CompletedTask;
    }
}
