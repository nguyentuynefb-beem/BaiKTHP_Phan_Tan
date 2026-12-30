using DocApproval.Contracts;
using DocApproval.DocumentApi.Data;
using DocApproval.DocumentApi.Domain;
using DocApproval.DocumentApi.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DocApproval.DocumentApi.Endpoints;

public static class DocumentEndpoints
{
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

        return group;
    }

    private static async Task<IResult> CreateDocumentAsync(
        CreateDocumentRequest request,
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

        if (assignedApproverId is { Length: > 100 })
        {
            return Results.BadRequest(new ApiError(
                "INVALID_APPROVER",
                "AssignedApproverId must be at most 100 characters.",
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
            var trimmedApprover = approverId.Trim();
            query = query.Where(d => d.AssignedApproverId == trimmedApprover);
        }

        if (!string.IsNullOrWhiteSpace(createdBy))
        {
            var trimmedCreator = createdBy.Trim();
            query = query.Where(d => d.CreatedBy == trimmedCreator);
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
}
