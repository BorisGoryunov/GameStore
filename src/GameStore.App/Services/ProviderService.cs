using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GameStore.App.Models;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace GameStore.App.Services;

public class ProviderService
{
    private readonly ProviderA _providerA;
    private readonly ProviderB _providerB;
    private readonly ILogger<ProviderService> _logger;
    private readonly AsyncRetryPolicy<ProviderResponse> _retryPolicy;
    private readonly AsyncRetryPolicy<ProviderResponse> _timeoutRetryPolicy;

    public ProviderService(ProviderA providerA,
        ProviderB providerB,
        ILogger<ProviderService> logger)
    {
        _providerA = providerA;
        _providerB = providerB;
        _logger = logger;

        // Политика повторов с экспоненциальным бэкоффом
        _retryPolicy = Policy<ProviderResponse>
            .Handle<HttpRequestException>()
            .Or<TimeoutException>()
            .OrResult(r => r is { IsSuccess: false, CanRetry: true })
            .WaitAndRetryAsync(
                3,
                attempt => TimeSpan.FromSeconds(Math.Pow(2, attempt)),
                onRetry: (result, timeSpan, retryCount, context) =>
                {
                    _logger.LogWarning(
                        "Provider retry {RetryCount} after {Delay}ms: {Error}",
                        retryCount,
                        timeSpan.TotalMilliseconds,
                        result.Exception?.Message ?? result.Result?.Error);
                });

        // Специальная политика для таймаутов - проверяем статус
        _timeoutRetryPolicy = Policy<ProviderResponse>
            .Handle<TimeoutException>()
            .RetryAsync(
                1,
                onRetry: (exception, retryCount) =>
                {
                    _logger.LogWarning(
                        "Timeout retry {RetryCount}, will check status",
                        retryCount);
                });
    }

    public async Task<string?> GetDeliverCode(string requestId, string sku, string orderNumber)
    {
        var request = new ProviderRequest
        {
            RequestId = requestId,
            Sku = sku,
            OrderId = orderNumber
        };

        try
        {
            // Пытаемся получить код от провайдера A с retry
            var response = await _retryPolicy.ExecuteAsync(async () =>
            {
                // using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                // var httpResponse = await _providerA.PostAsync(
                //     "/issue",
                //     new StringContent(JsonSerializer.Serialize(request)),
                //     cts.Token);
                //
                // if (!httpResponse.IsSuccessStatusCode)
                // {
                //     var errorContent = await httpResponse.Content.ReadAsStringAsync(cts.Token);
                //     return new ProviderResponse
                //     {
                //         IsSuccess = false,
                //         StatusCode = httpResponse.StatusCode,
                //         Error = errorContent,
                //         CanRetry = httpResponse.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
                //     };
                // }
                //
                // var result = await httpResponse.Content.ReadFromJsonAsync<ProviderResult>(cts.Token);
                //
                // return new ProviderResponse
                // {
                //     IsSuccess = true,
                //     Code = result?.Code,
                //     RequestId = result?.RequestId
                // };

                var result = await _providerA.Issue(request);
                
                return new ProviderResponse
                {
                    IsSuccess = true,
                    Code = result.Code,
                    RequestId = result.RequestId
                };
            });

            if (response.IsSuccess && !string.IsNullOrEmpty(response.Code))
            {
                return response.Code;
            }

            _logger.LogWarning("Provider A failed for {RequestId}: {Error}", requestId, response.Error);
            return null;
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Timeout for {RequestId}, will check status", requestId);

            // Проверяем статус у провайдера
            var status = await GetDeliveryStatus(requestId);
            if (status == "delivered")
            {
                var code = await GetDeliveredCode(requestId);
                if (!string.IsNullOrEmpty(code))
                {
                    return code;
                }
            }

            throw;
        }
    }

    public async Task<string?> GetDeliverCodeWithFallback(string requestId, string sku, string orderNumber)
    {
        var request = new ProviderRequest
        {
            RequestId = requestId,
            Sku = sku,
            OrderId = orderNumber
        };

        try
        {
            var response = await _retryPolicy.ExecuteAsync(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var httpResponse = await _providerB.PostAsync(
                    "/issue",
                    new StringContent(JsonSerializer.Serialize(request)),
                    cts.Token);

                if (!httpResponse.IsSuccessStatusCode)
                {
                    var errorContent = await httpResponse.Content.ReadAsStringAsync(cts.Token);

                    return new ProviderResponse
                    {
                        IsSuccess = false,
                        StatusCode = httpResponse.StatusCode,
                        Error = errorContent,
                        CanRetry = httpResponse.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
                    };
                }

                var result = await httpResponse.Content.ReadFromJsonAsync<ProviderResult>(cts.Token);

                return new ProviderResponse
                {
                    IsSuccess = true,
                    Code = result?.Code,
                    RequestId = result?.RequestId
                };
            });

            if (response.IsSuccess && !string.IsNullOrEmpty(response.Code))
            {
                return response.Code;
            }
        }
        catch (TimeoutException)
        {
            _logger.LogError("Fallback provider timeout for {RequestId}", requestId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallback provider failed for {RequestId}", requestId);
        }

        return null;
    }

    public async Task<string> GetDeliveryStatus(string requestId)
    {
        try
        {
            var response = await _providerA.GetStatus(requestId);

            // var response = await _providerA.GetAsync($"/status/{requestId}");
            // if (!response.IsSuccessStatusCode)
            // {
            //     return "unknown";
            // }
            //
            // var result = await response.Content.ReadFromJsonAsync<StatusResponse>();
            //
            // return result?.Status ?? "unknown";
            return response.Status ?? "unknown";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get status for {RequestId}", requestId);
            return "unknown";
        }
    }

    public async Task<string?> GetDeliveredCode(string requestId)
    {
        try
        {
            var response = await _providerA.GetCode(requestId);
            // var response = await _providerA.GetAsync($"/code/{requestId}");
            // if (!response.IsSuccessStatusCode)
            // {
            //     return null;
            // }
            //
            // var result = await response.Content.ReadFromJsonAsync<CodeResponse>();
            //
            //return result?.Code;
            return response.Code;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get code for {RequestId}", requestId);
            return null;
        }
    }
}