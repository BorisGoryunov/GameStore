using System.Net;

namespace GameStore.App.Models;

public class ProviderResponse
{
    public bool IsSuccess { get; init; }
    
    public HttpStatusCode StatusCode { get; set; }
    
    public string? Error { get; init; }
    
    public string? RequestId { get; set; }
    
    public string? Code { get; init; }
    
    public bool CanRetry { get; init; } = true;
}
