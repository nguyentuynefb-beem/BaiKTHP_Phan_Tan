using System.Text.Json;
using DocApproval.Contracts;
using RabbitMQ.Client;

namespace DocApproval.DocumentApi.Messaging;

public sealed class RabbitMqDocumentEventPublisher(
    RabbitMqConnectionManager connectionManager,
    ILogger<RabbitMqDocumentEventPublisher> logger) : IDocumentEventPublisher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<EventPublishResult> PublishStatusChangedAsync(
        DocumentStatusChangedEvent statusChangedEvent,
        CancellationToken cancellationToken = default)
    {
        byte[] payload;
        try
        {
            payload = JsonSerializer.SerializeToUtf8Bytes(statusChangedEvent, JsonOptions);
        }
        catch (JsonException ex)
        {
            logger.LogError(
                ex,
                "Failed to serialize event {EventType} ({EventId}) for Document {DocumentId} (CorrelationId={CorrelationId}).",
                statusChangedEvent.EventType,
                statusChangedEvent.EventId,
                statusChangedEvent.DocumentId,
                statusChangedEvent.CorrelationId);

            return new EventPublishResult(
                Published: false,
                Warning: $"Event '{statusChangedEvent.EventType}' could not be serialized: {ex.Message}");
        }

        try
        {
            await using var channel = await connectionManager.CreateChannelAsync(cancellationToken);

            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                MessageId = statusChangedEvent.EventId.ToString(),
                CorrelationId = statusChangedEvent.CorrelationId,
                Type = statusChangedEvent.EventType,
                Timestamp = new AmqpTimestamp(statusChangedEvent.OccurredAt.ToUnixTimeSeconds()),
                Headers = new Dictionary<string, object?>
                {
                    [RabbitMqConstants.CorrelationIdHeader] = statusChangedEvent.CorrelationId,
                    [RabbitMqConstants.RetryCountHeader] = 0
                }
            };

            await channel.BasicPublishAsync(
                exchange: RabbitMqConstants.EventsExchange,
                routingKey: statusChangedEvent.EventType,
                mandatory: false,
                basicProperties: properties,
                body: payload,
                cancellationToken: cancellationToken);

            logger.LogInformation(
                "Published event {EventType} ({EventId}) for Document {DocumentId} to exchange {Exchange} (CorrelationId={CorrelationId}).",
                statusChangedEvent.EventType,
                statusChangedEvent.EventId,
                statusChangedEvent.DocumentId,
                RabbitMqConstants.EventsExchange,
                statusChangedEvent.CorrelationId);

            return new EventPublishResult(Published: true);
        }
        catch (Exception ex)
        {
            await connectionManager.InvalidateConnectionAsync();

            logger.LogWarning(
                ex,
                "Failed to publish event {EventType} ({EventId}) for Document {DocumentId} (CorrelationId={CorrelationId}). Document state was already committed to PostgreSQL.",
                statusChangedEvent.EventType,
                statusChangedEvent.EventId,
                statusChangedEvent.DocumentId,
                statusChangedEvent.CorrelationId);

            return new EventPublishResult(
                Published: false,
                Warning: $"Document state was saved, but event '{statusChangedEvent.EventType}' could not be published to RabbitMQ: {ex.Message}");
        }
    }
}
