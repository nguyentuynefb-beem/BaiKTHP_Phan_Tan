using DocApproval.Contracts;

namespace DocApproval.NotificationService.Domain;

public sealed class NotificationRecord
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Guid DocumentId { get; set; }
    public string DocumentTitle { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DocumentStatus NewStatus { get; set; }
    public string RecipientId { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}
