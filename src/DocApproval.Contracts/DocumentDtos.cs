namespace DocApproval.Contracts;

public sealed record CreateDocumentRequest(
    string Title,
    string Content,
    string? AssignedApproverId = null);

public sealed record SubmitDocumentRequest(
    string? AssignedApproverId = null,
    string? Comment = null);

public sealed record ApproveDocumentRequest(
    string? Comment = null);

public sealed record RejectDocumentRequest(
    string Reason);

public sealed record DocumentHistoryDto(
    Guid Id,
    Guid DocumentId,
    string Action,
    DocumentStatus? FromStatus,
    DocumentStatus ToStatus,
    string ActorId,
    string ActorRole,
    string? Comment,
    string CorrelationId,
    DateTimeOffset OccurredAt);

public sealed record DocumentSummaryDto(
    Guid Id,
    string Title,
    DocumentStatus Status,
    string CreatedBy,
    string? AssignedApproverId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record DocumentDto(
    Guid Id,
    string Title,
    string Content,
    DocumentStatus Status,
    string CreatedBy,
    string? AssignedApproverId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<DocumentHistoryDto> Histories);

public sealed record DocumentActionResponse(
    DocumentDto Document,
    bool EventPublished,
    string? EventWarning,
    string CorrelationId);

public sealed record ApiError(
    string Code,
    string Message,
    string? CorrelationId = null);
