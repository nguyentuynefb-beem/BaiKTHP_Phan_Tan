using System.Text;
using System.Text.Json;
using DocApproval.Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace DocApproval.NotificationService.Messaging;

public sealed class DocumentEventConsumerService(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> options,
    ILogger<DocumentEventConsumerService> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly RabbitMqOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            logger.LogWarning("RabbitMq:Host is empty. DocumentEventConsumerService will remain idle.");
            return;
        }

        var reconnectDelay = TimeSpan.FromSeconds(Math.Max(1, _options.ReconnectDelaySeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            IConnection? connection = null;
            IChannel? channel = null;
            var shutdownSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var factory = new ConnectionFactory
                {
                    HostName = _options.Host,
                    Port = _options.Port,
                    UserName = _options.UserName,
                    Password = _options.Password,
                    VirtualHost = _options.VirtualHost,
                    ClientProvidedName = _options.ClientProvidedName,
                    AutomaticRecoveryEnabled = true,
                    TopologyRecoveryEnabled = true,
                    NetworkRecoveryInterval = reconnectDelay,
                    RequestedConnectionTimeout = TimeSpan.FromSeconds(Math.Max(1, _options.ConnectionTimeoutSeconds))
                };

                connection = await factory.CreateConnectionAsync(stoppingToken);
                connection.ConnectionShutdownAsync += (_, args) =>
                {
                    logger.LogWarning("RabbitMQ connection shut down: {ReplyText}.", args.ReplyText);
                    shutdownSignal.TrySetResult();
                    return Task.CompletedTask;
                };

                channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await RabbitMqTopology.DeclareAsync(channel, stoppingToken);
                await channel.BasicQosAsync(
                    prefetchSize: 0,
                    prefetchCount: _options.PrefetchCount == 0 ? (ushort)10 : _options.PrefetchCount,
                    global: false,
                    cancellationToken: stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, eventArgs) =>
                {
                    await HandleMessageAsync(channel, eventArgs, stoppingToken);
                };

                await channel.BasicConsumeAsync(
                    queue: RabbitMqConstants.MainQueue,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(
                    "Subscribed to RabbitMQ queue '{Queue}' at {Host}:{Port} (Prefetch={Prefetch}).",
                    RabbitMqConstants.MainQueue,
                    _options.Host,
                    _options.Port,
                    _options.PrefetchCount);

                using var reg = stoppingToken.Register(() => shutdownSignal.TrySetCanceled(stoppingToken));
                await shutdownSignal.Task;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "RabbitMQ consumer connection failed for {Host}:{Port}. Retrying in {Delay}s.",
                    _options.Host,
                    _options.Port,
                    reconnectDelay.TotalSeconds);
            }
            finally
            {
                if (channel is not null)
                {
                    try { await channel.DisposeAsync(); } catch { /* ignore cleanup error */ }
                }

                if (connection is not null)
                {
                    try { await connection.DisposeAsync(); } catch { /* ignore cleanup error */ }
                }
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(reconnectDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        BasicDeliverEventArgs eventArgs,
        CancellationToken cancellationToken)
    {
        var correlationId = eventArgs.BasicProperties.CorrelationId
            ?? TryReadHeaderString(eventArgs.BasicProperties.Headers, RabbitMqConstants.CorrelationIdHeader)
            ?? "unknown";

        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = correlationId,
            ["RoutingKey"] = eventArgs.RoutingKey
        });

        DocumentStatusChangedEvent? statusEvent;
        try
        {
            statusEvent = JsonSerializer.Deserialize<DocumentStatusChangedEvent>(eventArgs.Body.Span, JsonOptions);
            if (statusEvent is null || statusEvent.EventId == Guid.Empty)
            {
                logger.LogError(
                    "Invalid/poison message on queue '{Queue}' (DeliveryTag={DeliveryTag}, CorrelationId={CorrelationId}). Sending to DLQ.",
                    RabbitMqConstants.MainQueue,
                    eventArgs.DeliveryTag,
                    correlationId);

                await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken);
                return;
            }
        }
        catch (JsonException ex)
        {
            logger.LogError(
                ex,
                "Malformed JSON message on queue '{Queue}' (DeliveryTag={DeliveryTag}, CorrelationId={CorrelationId}). Sending to DLQ.",
                RabbitMqConstants.MainQueue,
                eventArgs.DeliveryTag,
                correlationId);

            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken);
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<NotificationProcessor>();
            await processor.ProcessAsync(statusEvent, cancellationToken);

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (Exception ex)
        {
            // Day 9 will upgrade transient errors to TTL retry queue (x-retry-count up to 3 attempts).
            // For Day 6, dead-letter without requeue to avoid tight infinite poison loops.
            logger.LogError(
                ex,
                "Failed to process event {EventId} ({EventType}) for Document {DocumentId} (CorrelationId={CorrelationId}). Sending to DLQ.",
                statusEvent.EventId,
                statusEvent.EventType,
                statusEvent.DocumentId,
                correlationId);

            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken);
        }
    }

    private static string? TryReadHeaderString(IDictionary<string, object?>? headers, string key)
    {
        if (headers is null || !headers.TryGetValue(key, out var raw) || raw is null)
        {
            return null;
        }

        return raw switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            string s => s,
            _ => raw.ToString()
        };
    }
}
