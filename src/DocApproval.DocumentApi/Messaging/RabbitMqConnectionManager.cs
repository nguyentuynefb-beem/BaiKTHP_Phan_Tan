using DocApproval.Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace DocApproval.DocumentApi.Messaging;

public sealed class RabbitMqConnectionManager(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqConnectionManager> logger) : IAsyncDisposable
{
    private readonly RabbitMqOptions _options = options.Value;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private IConnection? _connection;
    private bool _topologyDeclared;

    public async Task<IChannel> CreateChannelAsync(CancellationToken cancellationToken = default)
    {
        var connection = await EnsureConnectionAsync(cancellationToken);
        var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        if (!_topologyDeclared)
        {
            await _connectionLock.WaitAsync(cancellationToken);
            try
            {
                if (!_topologyDeclared)
                {
                    await DeclareTopologyAsync(channel, cancellationToken);
                    _topologyDeclared = true;
                }
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        return channel;
    }

    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var connection = await EnsureConnectionAsync(cancellationToken);
            return connection.IsOpen;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "RabbitMQ connectivity check failed for {Host}:{Port}.", _options.Host, _options.Port);
            return false;
        }
    }

    public async Task InvalidateConnectionAsync()
    {
        await _connectionLock.WaitAsync();
        try
        {
            _topologyDeclared = false;
            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Error while disposing invalidated RabbitMQ connection.");
            _connection = null;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private async Task<IConnection> EnsureConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
                _topologyDeclared = false;
            }

            if (string.IsNullOrWhiteSpace(_options.Host))
            {
                throw new InvalidOperationException(
                    "Missing configuration 'RabbitMq:Host'. Configure it via appsettings.Development.json or environment variable RabbitMq__Host.");
            }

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
                NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
                RequestedConnectionTimeout = TimeSpan.FromSeconds(Math.Max(1, _options.ConnectionTimeoutSeconds))
            };

            _connection = await factory.CreateConnectionAsync(cancellationToken);
            _topologyDeclared = false;

            logger.LogInformation(
                "Connected to RabbitMQ at {Host}:{Port} (vhost='{VirtualHost}').",
                _options.Host,
                _options.Port,
                _options.VirtualHost);

            return _connection;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public static async Task DeclareTopologyAsync(IChannel channel, CancellationToken cancellationToken = default)
    {
        // Exchanges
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

        // Main queue -> dead-letters rejected/poison messages to DLQ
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

        // Retry queue -> holds transient failures for TTL then routes back into main topic exchange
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

        // Dead-letter queue (terminal storage for poison / exhausted messages)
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

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }

        _connectionLock.Dispose();
    }
}
