using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace GameStore.App.Services;

public abstract class InMemoryProvider
{
    private readonly string _name;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, string> _issuedCodes = new();
    private readonly Random _random = Random.Shared;

    public double FailureRate { get; set; }
    public double TimeoutRate { get; set; }
    public int TimeoutMilliseconds { get; set; } = 150;
    public string[] AvailableCodes { get; set; } =
    [
        "LFXC-TNCS-BPCD", "P3EI-W8UO-9B4K", "FEL3-GUXN-TCCH",
        "YPLV-QK2Z-IUS5", "0K9E-P1FR-BY1U"
    ];

    protected InMemoryProvider(string name, ILogger logger)
    {
        _name = name;
        _logger = logger;
    }

    public async Task<ProviderIssueResult> IssueAsync(
        string requestId,
        string sku,
        CancellationToken cancellationToken)
    {
        if (_issuedCodes.TryGetValue(requestId, out var issuedCode))
        {
            return ProviderIssueResult.Success(issuedCode);
        }

        if (_random.NextDouble() < FailureRate)
        {
            await Task.Delay(10, cancellationToken);
            throw new ProviderException($"Provider {_name} unavailable")
            {
                IsOutOfStock = false
            };
        }

        if (_random.NextDouble() < TimeoutRate)
        {
            _issuedCodes.TryAdd(requestId, AllocateCode(sku));
            await Task.Delay(TimeoutMilliseconds + 20, cancellationToken);
            throw new TimeoutException($"Provider {_name} timed out");
        }

        var code = AllocateCode(sku);
        var finalCode = _issuedCodes.GetOrAdd(requestId, code);
        await Task.Delay(10, cancellationToken);
        return ProviderIssueResult.Success(finalCode);
    }

    public Task<string?> GetDeliveredCodeAsync(string requestId)
    {
        _issuedCodes.TryGetValue(requestId, out var code);
        return Task.FromResult(code);
    }

    private string AllocateCode(string sku)
    {
        var index = Math.Abs(_random.Next()) % AvailableCodes.Length;
        return AvailableCodes[index];
    }
}

public sealed record ProviderIssueResult(bool IsSuccess, string? Code, string? Error)
{
    public static ProviderIssueResult Success(string code) => new(true, code, null);
    public static ProviderIssueResult Failure(string error) => new(false, null, error);
}
