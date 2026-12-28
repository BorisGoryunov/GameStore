namespace GameStore.Api.Controllers;

public class CreateOrderRequest
{
    public string Sku { get; set; } = string.Empty;
    public string? OrderNumber { get; set; }
}
