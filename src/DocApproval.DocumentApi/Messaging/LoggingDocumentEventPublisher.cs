using DocApproval.Contracts;

namespace DocApproval.DocumentApi.Messaging;

public sealed class LoggingDocumentEventPublisher(ILogger<LoggingDocumentEventPublisher> logger)
    : IDocumentEventPublisher
{
    public Task<EventPublishResult> PublishStatusChangedAsync(
        DocumentStatusChangedEvent statusChangedEvent,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "Event {EventType} ({EventId}) generated for Document {DocumentId}: {PreviousStatus} -> {NewStatus} by {ActorId} (CorrelationId={CorrelationId}). RabbitMQ publishing will be enabled in Day 5.",
            statusChangedEvent.EventType,
            statusChangedEvent.EventId,
            statusChangedEvent.DocumentId,
            statusChangedEvent.PreviousStatus,
            statusChangedEvent.NewStatus,
            statusChangedEvent.ActorId,
            statusChangedEvent.CorrelationId);

        return Task.FromResult(new EventPublishResult(
            Published: false,
            Warning: "RabbitMQ publisher is not configured yet (scheduled for Day 5)."));
    }
}
