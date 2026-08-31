using GameStore.App.Services;
using Microsoft.AspNetCore.Mvc;

namespace GameStore.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class WebhookController : ControllerBase
{
    private readonly OrderService _orderService;
    private readonly ILogger<WebhookController> _logger;

    public WebhookController(OrderService orderService, ILogger<WebhookController> logger)
    {
        _orderService = orderService;
        _logger = logger;
    }

    [HttpPost("payment")]
    public async Task<IActionResult> ProcessPayment([FromBody] PaymentWebhook webhook)
    {
        try
        {
            if (webhook.Status != "paid")
            {
                _logger.LogInformation("Payment webhook status: {Status} for order {OrderId}", 
                    webhook.Status, webhook.OrderId);
                return Ok(new { status = "ignored", reason = "Payment failed" });
            }

            var order = await _orderService.ProcessPayment(
                webhook.EventId,
                webhook.OrderId,
                webhook.Amount,
                webhook.Currency);

            return Ok(new { status = "processed", orderId = order.Id });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process payment webhook");
            return StatusCode(500, new { error = "Internal server error" });
        }
    }
}

public class PaymentWebhook
{
    public string EventId { get; set; } = string.Empty;
    
    public string OrderId { get; set; } = string.Empty;
    
    public string Status { get; set; } = string.Empty;
    
    public decimal Amount { get; set; }
    
    public string Currency { get; set; } = string.Empty;
    
    public DateTime CreatedAt { get; set; }
}