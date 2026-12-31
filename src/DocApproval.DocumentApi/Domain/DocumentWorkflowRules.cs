using DocApproval.Contracts;
using DocApproval.DocumentApi.Infrastructure;

namespace DocApproval.DocumentApi.Domain;

public sealed record WorkflowGuardFailure(int StatusCode, ApiError Error);

public static class DocumentWorkflowRules
{
    public const int MaxApproverIdLength = 100;
    public const int MaxCommentLength = 1000;

    public static WorkflowGuardFailure? ValidateSubmit(
        Document document,
        UserContext user,
        string? requestedApproverId,
        string? comment,
        string correlationId,
        out string resolvedApproverId)
    {
        resolvedApproverId = string.Empty;

        if (!user.IsCreator)
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status403Forbidden,
                new ApiError("FORBIDDEN_ROLE", $"Only '{UserRoles.Creator}' can submit documents.", correlationId));
        }

        if (!string.Equals(document.CreatedBy, user.UserId, StringComparison.OrdinalIgnoreCase))
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status403Forbidden,
                new ApiError("NOT_DOCUMENT_OWNER", "Only the creator of this document can submit it.", correlationId));
        }

        if (document.Status != DocumentStatus.Draft)
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status409Conflict,
                new ApiError(
                    "INVALID_STATUS_TRANSITION",
                    $"Cannot submit document in status '{document.Status}'. Allowed source status: '{DocumentStatus.Draft}'.",
                    correlationId));
        }

        var approver = !string.IsNullOrWhiteSpace(requestedApproverId)
            ? requestedApproverId.Trim()
            : document.AssignedApproverId?.Trim();

        if (string.IsNullOrWhiteSpace(approver))
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status400BadRequest,
                new ApiError(
                    "APPROVER_REQUIRED",
                    "An assigned approver ID is required before submitting the document.",
                    correlationId));
        }

        if (approver.Length > MaxApproverIdLength)
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status400BadRequest,
                new ApiError(
                    "INVALID_APPROVER",
                    $"AssignedApproverId must be at most {MaxApproverIdLength} characters.",
                    correlationId));
        }

        if (comment is { Length: > MaxCommentLength })
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status400BadRequest,
                new ApiError(
                    "INVALID_COMMENT",
                    $"Comment must be at most {MaxCommentLength} characters.",
                    correlationId));
        }

        resolvedApproverId = approver;
        return null;
    }

    public static WorkflowGuardFailure? ValidateApprove(
        Document document,
        UserContext user,
        string? comment,
        string correlationId)
    {
        var failure = ValidateApproverTransition(document, user, "approve", correlationId);
        if (failure is not null)
        {
            return failure;
        }

        if (comment is { Length: > MaxCommentLength })
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status400BadRequest,
                new ApiError(
                    "INVALID_COMMENT",
                    $"Comment must be at most {MaxCommentLength} characters.",
                    correlationId));
        }

        return null;
    }

    public static WorkflowGuardFailure? ValidateReject(
        Document document,
        UserContext user,
        string? reason,
        string correlationId)
    {
        var failure = ValidateApproverTransition(document, user, "reject", correlationId);
        if (failure is not null)
        {
            return failure;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status400BadRequest,
                new ApiError(
                    "REJECT_REASON_REQUIRED",
                    "A non-empty reason is required when rejecting a document.",
                    correlationId));
        }

        if (reason.Trim().Length > MaxCommentLength)
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status400BadRequest,
                new ApiError(
                    "INVALID_COMMENT",
                    $"Reason must be at most {MaxCommentLength} characters.",
                    correlationId));
        }

        return null;
    }

    private static WorkflowGuardFailure? ValidateApproverTransition(
        Document document,
        UserContext user,
        string actionVerb,
        string correlationId)
    {
        if (!user.IsApprover)
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status403Forbidden,
                new ApiError("FORBIDDEN_ROLE", $"Only '{UserRoles.Approver}' can {actionVerb} documents.", correlationId));
        }

        if (document.Status != DocumentStatus.Submitted)
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status409Conflict,
                new ApiError(
                    "INVALID_STATUS_TRANSITION",
                    $"Cannot {actionVerb} document in status '{document.Status}'. Allowed source status: '{DocumentStatus.Submitted}'.",
                    correlationId));
        }

        if (string.IsNullOrWhiteSpace(document.AssignedApproverId) ||
            !string.Equals(document.AssignedApproverId, user.UserId, StringComparison.OrdinalIgnoreCase))
        {
            return new WorkflowGuardFailure(
                StatusCodes.Status403Forbidden,
                new ApiError(
                    "NOT_ASSIGNED_APPROVER",
                    $"User '{user.UserId}' is not the assigned approver for this document.",
                    correlationId));
        }

        return null;
    }
}
