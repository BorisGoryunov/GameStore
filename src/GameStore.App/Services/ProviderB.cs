namespace GameStore.App.Services;

public sealed class ProviderB : InMemoryProvider
{
    public ProviderB(Microsoft.Extensions.Logging.ILogger<ProviderB> logger)
        : base("B", logger)
    {
    }
}