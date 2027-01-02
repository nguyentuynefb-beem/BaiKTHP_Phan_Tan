using DocApproval.Contracts;

namespace DocApproval.NotificationService.Messaging;

public interface INotificationDispatcher
{
    Task DispatchAsync(
        IReadOnlyList<NotificationMessage> messages,
        CancellationToken cancellationToken = default);
}
