namespace DocApproval.Contracts;

public static class RabbitMqConstants
{
    public const string EventsExchange = "docapproval.events";
    public const string RetryExchange = "docapproval.retry";
    public const string DeadLetterExchange = "docapproval.dlx";

    public const string MainQueue = "notification.document-events";
    public const string RetryQueue = "notification.document-events.retry";
    public const string DeadLetterQueue = "notification.document-events.dlq";

    public const string AllDocumentEventsPattern = "document.*";
    public const string SubmittedRoutingKey = "document.submitted";
    public const string ApprovedRoutingKey = "document.approved";
    public const string RejectedRoutingKey = "document.rejected";

    public const string RetryRoutingKey = "notification.retry";
    public const string RetryReturnRoutingKey = "document.retry";
    public const string DeadLetterRoutingKey = "notification.dlq";

    public const string RetryCountHeader = "x-retry-count";
    public const string CorrelationIdHeader = "x-correlation-id";
    public const string ErrorReasonHeader = "x-error-reason";

    public const int RetryDelayMilliseconds = 5000;
    public const int MaxRetryCount = 3;
}
