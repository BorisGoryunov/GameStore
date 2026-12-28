using Microsoft.Extensions.Logging;

namespace GameStore.App.Services;

public class ProviderService
{
    private readonly ProviderA _providerA;
    private readonly ProviderB _providerB;
    private readonly ILogger<ProviderService> _logger;

    public ProviderService(
        ProviderA providerA,
        ProviderB providerB,
        ILogger<ProviderService> logger)
    {
        _providerA = providerA;
        _providerB = providerB;
        _logger = logger;
    }

    public async Task<string?> GetDeliverCode(string requestId, string sku, string orderNumber)
    {
        foreach (var provider in new InMemoryProvider[] { _providerA, _providerB })
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    var response = await provider.IssueAsync(requestId, sku, cts.Token);
                    if (response.IsSuccess && !string.IsNullOrWhiteSpace(response.Code))
                    {
                        return response.Code;
                    }
                }
                catch (TimeoutException)
                {
                    var existingCode = await provider.GetDeliveredCodeAsync(requestId);
                    if (!string.IsNullOrWhiteSpace(existingCode))
                    {
                        _logger.LogWarning(
                            "Timeout for {RequestId}; recovered issued code",
                            requestId);
                        return existingCode;
                    }
                }
                catch (ProviderException ex)
                {
                    _logger.LogWarning(ex, "Provider failure for {RequestId}", requestId);
                    break;
                }
                catch (OperationCanceledException)
                {
                    var existingCode = await provider.GetDeliveredCodeAsync(requestId);
                    if (!string.IsNullOrWhiteSpace(existingCode))
                    {
                        return existingCode;
                    }
                }

                await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt));
            }
        }
        return null;
    }

    public async Task<string?> GetDeliverCodeWithFallback(string requestId, string sku, string orderNumber)
    {
        return await GetDeliverCode(requestId, sku, orderNumber);
    }

    public async Task<string> GetDeliveryStatus(string requestId)
    {
        var code = await GetDeliveredCode(requestId);
        return code is null ? "unknown" : "delivered";
    }

    public async Task<string?> GetDeliveredCode(string requestId)
    {
        return await _providerA.GetDeliveredCodeAsync(requestId)
            ?? await _providerB.GetDeliveredCodeAsync(requestId);
    }
}