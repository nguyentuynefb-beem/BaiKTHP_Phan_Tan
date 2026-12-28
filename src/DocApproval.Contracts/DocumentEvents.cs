namespace DocApproval.Contracts;

public sealed record DocumentStatusChangedEvent(
    Guid EventId,
    string EventType,
    Guid DocumentId,
    string Title,
    DocumentStatus PreviousStatus,
    DocumentStatus NewStatus,
    string ActorId,
    string ActorRole,
    string CreatedBy,
    string? AssignedApproverId,
    string? Comment,
    string CorrelationId,
    DateTimeOffset OccurredAt);

public sealed record NotificationMessage(
    Guid NotificationId,
    Guid EventId,
    Guid DocumentId,
    string DocumentTitle,
    string EventType,
    DocumentStatus NewStatus,
    string RecipientId,
    string Message,
    string ActorId,
    string CorrelationId,
    DateTimeOffset CreatedAt);

public sealed record NotificationDto(
    Guid Id,
    Guid EventId,
    Guid DocumentId,
    string DocumentTitle,
    string EventType,
    DocumentStatus NewStatus,
    string RecipientId,
    string Message,
    string ActorId,
    string CorrelationId,
    DateTimeOffset CreatedAt);

public static class SignalRHubConstants
{
    public const string HubPath = "/hubs/notifications";
    public const string NotificationReceivedEvent = "NotificationReceived";
    public const string JoinUserGroupMethod = "JoinUserGroup";
    public const string JoinDocumentGroupMethod = "JoinDocumentGroup";
}

public static class SignalRGroups
{
    public static string ForUser(string userId) => $"user:{userId.Trim()}";
    public static string ForDocument(Guid documentId) => ForDocument(documentId.ToString());
    public static string ForDocument(string documentId) => $"document:{documentId.Trim()}";
}
