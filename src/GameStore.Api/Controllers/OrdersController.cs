using GameStore.App.Services;
using GameStore.Entities;
using Microsoft.AspNetCore.Mvc;

namespace GameStore.Api.Controllers;


[ApiController]
[Route("api/[controller]")]
public class OrdersController : ControllerBase
{
    private readonly OrderService _orderService;
    private readonly ILogger<OrdersController> _logger;

    public OrdersController(OrderService orderService, ILogger<OrdersController> logger)
    {
        _orderService = orderService;
        _logger = logger;
    }

    [HttpPost]
    public async Task<ActionResult<Order>> CreateOrder([FromBody] CreateOrderRequest request)
    {
        try
        {
            var order = await _orderService.CreateOrder(request.Sku, request.OrderNumber);
            return CreatedAtAction(nameof(GetOrder), new { id = order.Id }, order);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create order");
            return StatusCode(500, new { error = "Failed to create order" });
        }
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Order>> GetOrder(int id)
    {
        var order = await _orderService.GetOrder(id);
        if (order == null)
        {
            return NotFound();
        }
        return Ok(order);
    }

    [HttpPost("reconcile")]
    public async Task<IActionResult> Reconcile()
    {
        var result = await _orderService.ReconcileAsync();
        return Ok(result);
    }
}

public class CreateOrderRequest
{
    public string Sku { get; set; } = string.Empty;
    public string? OrderNumber { get; set; }
}