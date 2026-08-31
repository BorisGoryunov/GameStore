namespace GameStore.App.Services;

public class ProviderB
{
    public async Task<string?> GetDeliveredCode(string requestId)
    {
        return await Task.FromResult("Code BBB");
    }
}