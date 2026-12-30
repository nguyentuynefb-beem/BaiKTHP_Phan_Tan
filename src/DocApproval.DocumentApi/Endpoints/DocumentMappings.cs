using DocApproval.Contracts;
using DocApproval.DocumentApi.Domain;

namespace DocApproval.DocumentApi.Endpoints;

internal static class DocumentMappings
{
    public static DocumentSummaryDto ToSummaryDto(this Document document) =>
        new(
            document.Id,
            document.Title,
            document.Status,
            document.CreatedBy,
            document.AssignedApproverId,
            document.CreatedAt,
            document.UpdatedAt);

    public static DocumentHistoryDto ToDto(this DocumentHistory history) =>
        new(
            history.Id,
            history.DocumentId,
            history.Action,
            history.FromStatus,
            history.ToStatus,
            history.ActorId,
            history.ActorRole,
            history.Comment,
            history.CorrelationId,
            history.OccurredAt);

    public static DocumentDto ToDto(this Document document) =>
        new(
            document.Id,
            document.Title,
            document.Content,
            document.Status,
            document.CreatedBy,
            document.AssignedApproverId,
            document.CreatedAt,
            document.UpdatedAt,
            document.Histories
                .OrderBy(h => h.OccurredAt)
                .Select(h => h.ToDto())
                .ToList());
}
