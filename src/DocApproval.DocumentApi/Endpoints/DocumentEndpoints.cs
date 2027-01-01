using System.Text.Json;
using DocApproval.Contracts;
using DocApproval.DocumentApi.Data;
using DocApproval.DocumentApi.Domain;
using DocApproval.DocumentApi.Infrastructure;
using DocApproval.DocumentApi.Messaging;
using Microsoft.EntityFrameworkCore;

namespace DocApproval.DocumentApi.Endpoints;

public static class DocumentEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static RouteGroupBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/documents")
            .WithTags("Documents");

        group.MapPost("/", CreateDocumentAsync)
            .WithName("CreateDocument")
            .Produces<DocumentDto>(StatusCodes.Status201Created)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status403Forbidden);

        group.MapGet("/", GetDocumentsAsync)
            .WithName("GetDocuments")
            .Produces<IReadOnlyList<DocumentSummaryDto>>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest);

        group.MapGet("/{id:guid}", GetDocumentByIdAsync)
            .WithName("GetDocumentById")
            .Produces<DocumentDto>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/submit", SubmitDocumentAsync)
            .WithName("SubmitDocument")
            .Produces<DocumentActionResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/approve", ApproveDocumentAsync)
            .WithName("ApproveDocument")
            .Produces<DocumentActionResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/reject", RejectDocumentAsync)
            .WithName("RejectDocument")
            .Produces<DocumentActionResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status409Conflict);

        return group;
    }

    private static async Task<IResult> CreateDocumentAsync(
        HttpContext httpContext,
        DocumentDbContext db,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var correlationId = httpContext.GetCorrelationId();
        var logger = loggerFactory.CreateLogger("DocumentEndpoints");

        if (!httpContext.TryGetUserContext(out var user, out var errorResult))
        {
            return errorResult!;
        }

        if (!user!.IsCreator)
        {
            return Results.Json(
                new ApiError("FORBIDDEN_ROLE", $"Only '{UserRoles.Creator}' can create documents.", correlationId),
                statusCode: StatusCodes.Status403Forbidden);
        }

        var (request, jsonError) = await ReadOptionalJsonAsync<CreateDocumentRequest>(httpContext, correlationId, cancellationToken);
        if (jsonError is not null)
        {
            return jsonError;
        }

        if (request is null)
        {
            return Results.BadRequest(new ApiError(
                "EMPTY_REQUEST_BODY",
                "Request body is required when creating a document.",
                correlationId));
        }

        var title = request.Title?.Trim();
        var content = request.Content?.Trim();
        var assignedApproverId = string.IsNullOrWhiteSpace(request.AssignedApproverId)
            ? null
            : request.AssignedApproverId.Trim();

        if (string.IsNullOrWhiteSpace(title) || title.Length > 200)
        {
            return Results.BadRequest(new ApiError(
                "INVALID_TITLE",
                "Title is required and must be at most 200 characters.",
                correlationId));
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return Results.BadRequest(new ApiError(
                "INVALID_CONTENT",
                "Content is required.",
                correlationId));
        }

        if (assignedApproverId is { Length: > DocumentWorkflowRules.MaxApproverIdLength })
        {
            return Results.BadRequest(new ApiError(
                "INVALID_APPROVER",
                $"AssignedApproverId must be at most {DocumentWorkflowRules.MaxApproverIdLength} characters.",
                correlationId));
        }

        var now = DateTimeOffset.UtcNow;
        var document = new Document
        {
            Id = Guid.NewGuid(),
            Title = title,
            Content = content,
            Status = DocumentStatus.Draft,
            CreatedBy = user.UserId,
            AssignedApproverId = assignedApproverId,
            CreatedAt = now,
            UpdatedAt = now
        };

        document.Histories.Add(new DocumentHistory
        {
            Id = Guid.NewGuid(),
            DocumentId = document.Id,
            Action = "Created",
            FromStatus = null,
            ToStatus = DocumentStatus.Draft,
            ActorId = user.UserId,
            ActorRole = user.Role,
            Comment = assignedApproverId is null
                ? "Document created as Draft."
                : $"Document created as Draft and assigned to approver '{assignedApproverId}'.",
            CorrelationId = correlationId,
            OccurredAt = now
        });

        db.Documents.Add(document);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Created document {DocumentId} in Draft status by {UserId}.",
            document.Id,
            user.UserId);

        return Results.Created($"/documents/{document.Id}", document.ToDto());
    }

    private static async Task<IResult> GetDocumentsAsync(
        string? status,
        string? approverId,
        string? createdBy,
        HttpContext httpContext,
        DocumentDbContext db,
        CancellationToken cancellationToken)
    {
        var correlationId = httpContext.GetCorrelationId();
        var query = db.Documents.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DocumentStatus>(status.Trim(), ignoreCase: true, out var parsedStatus))
            {
                return Results.BadRequest(new ApiError(
                    "INVALID_STATUS_FILTER",
                    $"Status '{status}' is invalid. Allowed values: Draft, Submitted, Approved, Rejected.",
                    correlationId));
            }

            query = query.Where(d => d.Status == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(approverId))
        {
            var normalizedApprover = approverId.Trim().ToLowerInvariant();
            query = query.Where(d =>
                d.AssignedApproverId != null &&
                d.AssignedApproverId.ToLower() == normalizedApprover);
        }

        if (!string.IsNullOrWhiteSpace(createdBy))
        {
            var normalizedCreator = createdBy.Trim().ToLowerInvariant();
            query = query.Where(d => d.CreatedBy.ToLower() == normalizedCreator);
        }

        var items = await query
            .OrderByDescending(d => d.UpdatedAt)
            .Select(d => new DocumentSummaryDto(
                d.Id,
                d.Title,
                d.Status,
                d.CreatedBy,
                d.AssignedApproverId,
                d.CreatedAt,
                d.UpdatedAt))
            .ToListAsync(cancellationToken);

        return Results.Ok(items);
    }

    private static async Task<IResult> GetDocumentByIdAsync(
        Guid id,
        HttpContext httpContext,
        DocumentDbContext db,
        CancellationToken cancellationToken)
    {
        var correlationId = httpContext.GetCorrelationId();

        var document = await db.Documents
            .AsNoTracking()
            .Include(d => d.Histories)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

        if (document is null)
        {
            return Results.NotFound(new ApiError(
                "DOCUMENT_NOT_FOUND",
                $"Document '{id}' was not found.",
                correlationId));
        }

        return Results.Ok(document.ToDto());
    }

    private static async Task<IResult> SubmitDocumentAsync(
        Guid id,
        HttpContext httpContext,
        DocumentDbContext db,
        IDocumentEventPublisher eventPublisher,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var correlationId = httpContext.GetCorrelationId();
        var logger = loggerFactory.CreateLogger("DocumentEndpoints");

        if (!httpContext.TryGetUserContext(out var user, out var errorResult))
        {
            return errorResult!;
        }

        var (request, jsonError) = await ReadOptionalJsonAsync<SubmitDocumentRequest>(httpContext, correlationId, cancellationToken);
        if (jsonError is not null)
        {
            return jsonError;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var document = await db.Documents
            .Include(d => d.Histories)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

        if (document is null)
        {
            return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Document '{id}' was not found.", correlationId));
        }

        var comment = string.IsNullOrWhiteSpace(request?.Comment) ? null : request.Comment.Trim();
        var guardFailure = DocumentWorkflowRules.ValidateSubmit(
            document,
            user!,
            request?.AssignedApproverId,
            comment,
            correlationId,
            out var resolvedApproverId);

        if (guardFailure is not null)
        {
            return Results.Json(guardFailure.Error, statusCode: guardFailure.StatusCode);
        }

        var previousStatus = document.Status;
        var now = DateTimeOffset.UtcNow;

        document.AssignedApproverId = resolvedApproverId;
        document.Status = DocumentStatus.Submitted;
        document.UpdatedAt = now;

        document.Histories.Add(new DocumentHistory
        {
            Id = Guid.NewGuid(),
            DocumentId = document.Id,
            Action = "Submitted",
            FromStatus = previousStatus,
            ToStatus = DocumentStatus.Submitted,
            ActorId = user!.UserId,
            ActorRole = user.Role,
            Comment = comment ?? $"Submitted for approval by '{resolvedApproverId}'.",
            CorrelationId = correlationId,
            OccurredAt = now
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var statusEvent = new DocumentStatusChangedEvent(
            EventId: Guid.NewGuid(),
            EventType: RabbitMqConstants.SubmittedRoutingKey,
            DocumentId: document.Id,
            Title: document.Title,
            PreviousStatus: previousStatus,
            NewStatus: document.Status,
            ActorId: user.UserId,
            ActorRole: user.Role,
            CreatedBy: document.CreatedBy,
            AssignedApproverId: document.AssignedApproverId,
            Comment: comment,
            CorrelationId: correlationId,
            OccurredAt: now);

        var publishResult = await eventPublisher.PublishStatusChangedAsync(statusEvent, cancellationToken);

        logger.LogInformation(
            "Document {DocumentId} transitioned {PreviousStatus} -> {NewStatus} by {UserId} (Approver={ApproverId}, EventPublished={EventPublished}).",
            document.Id,
            previousStatus,
            document.Status,
            user.UserId,
            document.AssignedApproverId,
            publishResult.Published);

        return Results.Ok(new DocumentActionResponse(
            document.ToDto(),
            publishResult.Published,
            publishResult.Warning,
            correlationId));
    }

    private static async Task<IResult> ApproveDocumentAsync(
        Guid id,
        HttpContext httpContext,
        DocumentDbContext db,
        IDocumentEventPublisher eventPublisher,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var correlationId = httpContext.GetCorrelationId();
        var logger = loggerFactory.CreateLogger("DocumentEndpoints");

        if (!httpContext.TryGetUserContext(out var user, out var errorResult))
        {
            return errorResult!;
        }

        var (request, jsonError) = await ReadOptionalJsonAsync<ApproveDocumentRequest>(httpContext, correlationId, cancellationToken);
        if (jsonError is not null)
        {
            return jsonError;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var document = await db.Documents
            .Include(d => d.Histories)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

        if (document is null)
        {
            return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Document '{id}' was not found.", correlationId));
        }

        var comment = string.IsNullOrWhiteSpace(request?.Comment) ? null : request.Comment.Trim();
        var guardFailure = DocumentWorkflowRules.ValidateApprove(document, user!, comment, correlationId);
        if (guardFailure is not null)
        {
            return Results.Json(guardFailure.Error, statusCode: guardFailure.StatusCode);
        }

        var previousStatus = document.Status;
        var now = DateTimeOffset.UtcNow;

        document.Status = DocumentStatus.Approved;
        document.UpdatedAt = now;

        document.Histories.Add(new DocumentHistory
        {
            Id = Guid.NewGuid(),
            DocumentId = document.Id,
            Action = "Approved",
            FromStatus = previousStatus,
            ToStatus = DocumentStatus.Approved,
            ActorId = user!.UserId,
            ActorRole = user.Role,
            Comment = comment ?? "Document approved.",
            CorrelationId = correlationId,
            OccurredAt = now
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var statusEvent = new DocumentStatusChangedEvent(
            EventId: Guid.NewGuid(),
            EventType: RabbitMqConstants.ApprovedRoutingKey,
            DocumentId: document.Id,
            Title: document.Title,
            PreviousStatus: previousStatus,
            NewStatus: document.Status,
            ActorId: user.UserId,
            ActorRole: user.Role,
            CreatedBy: document.CreatedBy,
            AssignedApproverId: document.AssignedApproverId,
            Comment: comment,
            CorrelationId: correlationId,
            OccurredAt: now);

        var publishResult = await eventPublisher.PublishStatusChangedAsync(statusEvent, cancellationToken);

        logger.LogInformation(
            "Document {DocumentId} transitioned {PreviousStatus} -> {NewStatus} by {UserId} (EventPublished={EventPublished}).",
            document.Id,
            previousStatus,
            document.Status,
            user.UserId,
            publishResult.Published);

        return Results.Ok(new DocumentActionResponse(
            document.ToDto(),
            publishResult.Published,
            publishResult.Warning,
            correlationId));
    }

    private static async Task<IResult> RejectDocumentAsync(
        Guid id,
        HttpContext httpContext,
        DocumentDbContext db,
        IDocumentEventPublisher eventPublisher,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var correlationId = httpContext.GetCorrelationId();
        var logger = loggerFactory.CreateLogger("DocumentEndpoints");

        if (!httpContext.TryGetUserContext(out var user, out var errorResult))
        {
            return errorResult!;
        }

        var (request, jsonError) = await ReadOptionalJsonAsync<RejectDocumentRequest>(httpContext, correlationId, cancellationToken);
        if (jsonError is not null)
        {
            return jsonError;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var document = await db.Documents
            .Include(d => d.Histories)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

        if (document is null)
        {
            return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Document '{id}' was not found.", correlationId));
        }

        var reason = request?.Reason?.Trim();
        var guardFailure = DocumentWorkflowRules.ValidateReject(document, user!, reason, correlationId);
        if (guardFailure is not null)
        {
            return Results.Json(guardFailure.Error, statusCode: guardFailure.StatusCode);
        }

        var previousStatus = document.Status;
        var now = DateTimeOffset.UtcNow;

        document.Status = DocumentStatus.Rejected;
        document.UpdatedAt = now;

        document.Histories.Add(new DocumentHistory
        {
            Id = Guid.NewGuid(),
            DocumentId = document.Id,
            Action = "Rejected",
            FromStatus = previousStatus,
            ToStatus = DocumentStatus.Rejected,
            ActorId = user!.UserId,
            ActorRole = user.Role,
            Comment = reason,
            CorrelationId = correlationId,
            OccurredAt = now
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var statusEvent = new DocumentStatusChangedEvent(
            EventId: Guid.NewGuid(),
            EventType: RabbitMqConstants.RejectedRoutingKey,
            DocumentId: document.Id,
            Title: document.Title,
            PreviousStatus: previousStatus,
            NewStatus: document.Status,
            ActorId: user.UserId,
            ActorRole: user.Role,
            CreatedBy: document.CreatedBy,
            AssignedApproverId: document.AssignedApproverId,
            Comment: reason,
            CorrelationId: correlationId,
            OccurredAt: now);

        var publishResult = await eventPublisher.PublishStatusChangedAsync(statusEvent, cancellationToken);

        logger.LogInformation(
            "Document {DocumentId} transitioned {PreviousStatus} -> {NewStatus} by {UserId} (EventPublished={EventPublished}).",
            document.Id,
            previousStatus,
            document.Status,
            user.UserId,
            publishResult.Published);

        return Results.Ok(new DocumentActionResponse(
            document.ToDto(),
            publishResult.Published,
            publishResult.Warning,
            correlationId));
    }

    private static async Task<(T? Value, IResult? ErrorResult)> ReadOptionalJsonAsync<T>(
        HttpContext httpContext,
        string correlationId,
        CancellationToken cancellationToken) where T : class
    {
        if (httpContext.Request.ContentLength is 0)
        {
            return (null, null);
        }

        if (httpContext.Request.ContentLength is null && string.IsNullOrWhiteSpace(httpContext.Request.ContentType))
        {
            return (null, null);
        }

        try
        {
            var value = await JsonSerializer.DeserializeAsync<T>(
                httpContext.Request.Body,
                JsonOptions,
                cancellationToken);
            return (value, null);
        }
        catch (JsonException)
        {
            return (null, Results.BadRequest(new ApiError(
                "INVALID_JSON",
                "Request body contains invalid JSON.",
                correlationId)));
        }
    }
}
