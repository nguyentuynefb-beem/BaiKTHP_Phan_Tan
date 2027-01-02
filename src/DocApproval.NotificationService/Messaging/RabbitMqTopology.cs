using DocApproval.Contracts;
using RabbitMQ.Client;

namespace DocApproval.NotificationService.Messaging;

public static class RabbitMqTopology
{
    public static async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken = default)
    {
        await channel.ExchangeDeclareAsync(
            exchange: RabbitMqConstants.EventsExchange,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            exchange: RabbitMqConstants.RetryExchange,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            exchange: RabbitMqConstants.DeadLetterExchange,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        var mainQueueArgs = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = RabbitMqConstants.DeadLetterExchange,
            ["x-dead-letter-routing-key"] = RabbitMqConstants.DeadLetterRoutingKey
        };

        await channel.QueueDeclareAsync(
            queue: RabbitMqConstants.MainQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: mainQueueArgs,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqConstants.MainQueue,
            exchange: RabbitMqConstants.EventsExchange,
            routingKey: RabbitMqConstants.AllDocumentEventsPattern,
            cancellationToken: cancellationToken);

        var retryQueueArgs = new Dictionary<string, object?>
        {
            ["x-message-ttl"] = RabbitMqConstants.RetryDelayMilliseconds,
            ["x-dead-letter-exchange"] = RabbitMqConstants.EventsExchange,
            ["x-dead-letter-routing-key"] = RabbitMqConstants.RetryReturnRoutingKey
        };

        await channel.QueueDeclareAsync(
            queue: RabbitMqConstants.RetryQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: retryQueueArgs,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqConstants.RetryQueue,
            exchange: RabbitMqConstants.RetryExchange,
            routingKey: RabbitMqConstants.RetryRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqConstants.DeadLetterQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqConstants.DeadLetterQueue,
            exchange: RabbitMqConstants.DeadLetterExchange,
            routingKey: RabbitMqConstants.DeadLetterRoutingKey,
            cancellationToken: cancellationToken);
    }
}
