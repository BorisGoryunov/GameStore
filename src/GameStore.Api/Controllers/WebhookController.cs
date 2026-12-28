using GameStore.App.Services;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Serialization;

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
            if (webhook.Status == "failed")
            {
                var failedOrder = await _orderService.ProcessPaymentFailed(
                    webhook.EventId,
                    webhook.OrderId);
                return Ok(new { status = "processed", orderId = failedOrder.Id });
            }

            if (webhook.Status != "paid")
            {
                _logger.LogWarning("Unknown payment webhook status {Status}", webhook.Status);
                return Ok(new { status = "ignored", reason = "Unknown status" });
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
    [JsonPropertyName("event_id")]
    public string EventId { get; set; } = string.Empty;

    [JsonPropertyName("order_id")]
    public string OrderId { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; }
}