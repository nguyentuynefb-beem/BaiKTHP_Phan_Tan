namespace DocApproval.NotificationService.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
    public string ClientProvidedName { get; set; } = "docapproval-notification-service";
    public int ConnectionTimeoutSeconds { get; set; } = 5;
    public ushort PrefetchCount { get; set; } = 10;
    public int ReconnectDelaySeconds { get; set; } = 5;
}
