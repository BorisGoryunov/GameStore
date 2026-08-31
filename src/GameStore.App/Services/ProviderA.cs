using GameStore.App.Models;

namespace GameStore.App.Services;

public class ProviderA
{
    public async Task<ProviderResult> Issue(ProviderRequest request)
    {
        var result = new ProviderResult
        {
            Status = "OK",
            Code = "Code OK",
            RequestId = request.RequestId
        };
        
        return await Task.FromResult(result);
    }
    
    public async Task<StatusResponse> GetStatus(string requestId)
    {
        var response = new StatusResponse
        {
            Status = "status AAA"
        };
        
        return await Task.FromResult(response);        
    }

    public async Task<ProviderResponse> GetCode(string requestId)
    {
        var response = new ProviderResponse
        {
            IsSuccess = true,
            Code = "code AAA",
            RequestId = requestId
        };
        
        return await Task.FromResult(response);        
    }
}