using DocApproval.Contracts;

namespace DocApproval.DocumentApi.Infrastructure;

public sealed record UserContext(string UserId, string Role)
{
    public bool IsCreator => string.Equals(Role, UserRoles.Creator, StringComparison.OrdinalIgnoreCase);
    public bool IsApprover => string.Equals(Role, UserRoles.Approver, StringComparison.OrdinalIgnoreCase);
}

public static class UserContextExtensions
{
    public const int MaxUserIdLength = 100;

    public static bool TryGetUserContext(
        this HttpContext context,
        out UserContext? userContext,
        out IResult? errorResult)
    {
        var correlationId = context.GetCorrelationId();
        var rawUserId = context.Request.Headers[HttpHeaderConstants.UserId].FirstOrDefault();
        var rawRole = context.Request.Headers[HttpHeaderConstants.UserRole].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(rawUserId))
        {
            userContext = null;
            errorResult = Results.BadRequest(new ApiError(
                "MISSING_USER_ID",
                $"Header '{HttpHeaderConstants.UserId}' is required.",
                correlationId));
            return false;
        }

        var userId = rawUserId.Trim();
        if (userId.Length > MaxUserIdLength)
        {
            userContext = null;
            errorResult = Results.BadRequest(new ApiError(
                "INVALID_USER_ID",
                $"Header '{HttpHeaderConstants.UserId}' must be at most {MaxUserIdLength} characters.",
                correlationId));
            return false;
        }

        if (string.IsNullOrWhiteSpace(rawRole) || !UserRoles.IsValid(rawRole.Trim()))
        {
            userContext = null;
            errorResult = Results.BadRequest(new ApiError(
                "INVALID_USER_ROLE",
                $"Header '{HttpHeaderConstants.UserRole}' must be '{UserRoles.Creator}' or '{UserRoles.Approver}'.",
                correlationId));
            return false;
        }

        userContext = new UserContext(
            userId,
            UserRoles.Normalize(rawRole.Trim()));
        errorResult = null;
        return true;
    }
}
