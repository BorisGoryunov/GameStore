namespace GameStore.App.Services;

public sealed record ProviderIssueResult(bool IsSuccess, string? Code, string? Error)
{
    public static ProviderIssueResult Success(string code) => new(true, code, null);
    public static ProviderIssueResult Failure(string error) => new(false, null, error);
}
