using DocApproval.Contracts;

namespace DocApproval.DocumentApi.Messaging;

public sealed record EventPublishResult(bool Published, string? Warning = null);

public interface IDocumentEventPublisher
{
    Task<EventPublishResult> PublishStatusChangedAsync(
        DocumentStatusChangedEvent statusChangedEvent,
        CancellationToken cancellationToken = default);
}
