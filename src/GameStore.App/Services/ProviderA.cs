namespace GameStore.App.Services;

public sealed class ProviderA : InMemoryProvider
{
    public ProviderA(Microsoft.Extensions.Logging.ILogger<ProviderA> logger)
        : base("A", logger)
    {
    }
}