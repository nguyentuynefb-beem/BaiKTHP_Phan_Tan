namespace DocApproval.Contracts;

public static class HttpHeaderConstants
{
    public const string UserId = "X-User-Id";
    public const string UserRole = "X-User-Role";
    public const string CorrelationId = "X-Correlation-Id";
}

public static class UserRoles
{
    public const string Creator = "Creator";
    public const string Approver = "Approver";

    public static bool IsValid(string? role) =>
        string.Equals(role, Creator, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role, Approver, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string role) =>
        string.Equals(role, Approver, StringComparison.OrdinalIgnoreCase)
            ? Approver
            : Creator;
}
