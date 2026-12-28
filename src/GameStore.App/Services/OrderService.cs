using GameStore.Data;
using GameStore.Entities;
using GameStore.Entities.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;

namespace GameStore.App.Services;

public class OrderService
{
    private readonly AppDbContext _dbContext;
    private readonly ILogger<OrderService> _logger;
    private readonly ProviderService _providerService;
    private readonly IServiceScopeFactory _scopeFactory;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> EventLocks = new();
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> OrderLocks = new();
    private static readonly ConcurrentDictionary<string, (string EventId, decimal Amount, string Currency)> PendingPayments = new();

    public OrderService(
        AppDbContext dbContext,
        ILogger<OrderService> logger,
        ProviderService providerService,
        IServiceScopeFactory scopeFactory)
    {
        _dbContext = dbContext;
        _logger = logger;
        _providerService = providerService;
        _scopeFactory = scopeFactory;
    }

    public async Task<Order> CreateOrder(string sku)
    {
        return await CreateOrder(sku, null);
    }

    public async Task<Order> CreateOrder(string sku, string? orderNumber)
    {
        var order = new Order
        {
            OrderNumber = string.IsNullOrWhiteSpace(orderNumber)
                ? $"ORD-{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x8}-{Random.Shared.Next(1000, 9999)}"
                : orderNumber,
            Sku = sku,
            Status = OrderStatus.Created,
            Price = GetPriceForSku(sku),
            Currency = "RUB",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await _dbContext.AddAsync(order);
        await _dbContext.SaveChangesAsync();

        _logger.LogInformation("Order created: {OrderNumber}", order.OrderNumber);
        if (PendingPayments.TryRemove(order.OrderNumber, out var pending))
        {
            await ProcessPayment(pending.EventId, order.OrderNumber, pending.Amount, pending.Currency);
        }
        return order;
    }

    public async Task<Order?> GetOrder(int orderId)
    {
        return await _dbContext.Set<Order>().FindAsync(orderId);
    }

    public async Task<object> ReconcileAsync()
    {
        var candidates = await _dbContext.Set<Order>()
            .Where(o => o.Status == OrderStatus.Paid ||
                        o.Status == OrderStatus.Delivering ||
                        o.Status == OrderStatus.OutOfStock ||
                        o.Status == OrderStatus.DeliveryFailed)
            .Select(o => o.Id)
            .ToListAsync();

        var recovered = 0;
        foreach (var orderId in candidates)
        {
            if (await DeliverOrder(orderId))
            {
                recovered++;
            }
        }

        return new
        {
            checkedOrders = candidates.Count,
            recoveredOrders = recovered
        };
    }

    public async Task<Order> ProcessPayment(string eventId, string orderNumber, decimal amount, string currency)
    {
        var eventLock = EventLocks.GetOrAdd(eventId, _ => new SemaphoreSlim(1, 1));
        await eventLock.WaitAsync();
        try
        {
            var existingKey = await _dbContext.Set<IdempotencyKey>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.KeyType == "webhook" && x.KeyValue == eventId);

            if (existingKey is not null)
            {
                var existingOrder = await _dbContext.Set<Order>()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == existingKey.OrderId);
                if (existingOrder is not null)
                {
                    _logger.LogInformation("Duplicate webhook {EventId} ignored", eventId);
                    return existingOrder;
                }
            }

            var order = await _dbContext.Set<Order>()
                .FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);

            if (order is null)
            {
                PendingPayments[orderNumber] = (eventId, amount, currency);
                _logger.LogInformation(
                    "Payment webhook for unknown order {OrderNumber} stored for replay",
                    orderNumber);
                return new Order
                {
                    Id = 0,
                    OrderNumber = orderNumber,
                    Sku = "",
                    Currency = currency,
                    Status = OrderStatus.Paid,
                    Price = amount,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
            }

            if (order.Status is OrderStatus.Delivered or OrderStatus.PaymentFailed)
            {
                await AddWebhookIdempotencyKey(order, eventId);
                return order;
            }

            if (order.Status == OrderStatus.Created)
            {
                if (amount != order.Price || currency != order.Currency)
                {
                    throw new InvalidOperationException("Webhook amount or currency does not match the order");
                }

                order.Status = OrderStatus.Paid;
                order.Version++;
                order.UpdatedAt = DateTime.UtcNow;
                await _dbContext.AddAsync(new IdempotencyKey
                {
                    KeyType = "webhook",
                    KeyValue = eventId,
                    OrderId = order.Id,
                    Order = order,
                    ResponseData = "{\"status\":\"processed\"}",
                    CreatedAt = DateTime.UtcNow
                });
                await RecordMoneyOperation(order, "payment_received", amount);
                await _dbContext.SaveChangesAsync();
                _logger.LogInformation("Payment processed for order {OrderNumber}", orderNumber);
            }
            else
            {
                await AddWebhookIdempotencyKey(order, eventId);
            }

            if (order.Status is OrderStatus.Paid or OrderStatus.OutOfStock or OrderStatus.DeliveryFailed)
            {
                _ = Task.Run(async () =>
                {
                    using var scope = _scopeFactory.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<OrderService>();
                    await service.DeliverOrder(order.Id);
                });
            }
            return order;
        }
        finally
        {
            eventLock.Release();
        }
    }

    public async Task<Order> ProcessPaymentFailed(string eventId, string orderNumber)
    {
        var eventLock = EventLocks.GetOrAdd(eventId, _ => new SemaphoreSlim(1, 1));
        await eventLock.WaitAsync();
        try
        {
            var existingKey = await _dbContext.Set<IdempotencyKey>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.KeyType == "webhook" && x.KeyValue == eventId);
            if (existingKey is not null)
            {
                return await _dbContext.Set<Order>().AsNoTracking()
                    .FirstAsync(x => x.Id == existingKey.OrderId);
            }

            var order = await _dbContext.Set<Order>()
                .FirstOrDefaultAsync(x => x.OrderNumber == orderNumber);
            if (order is null)
            {
                return new Order
                {
                    Id = 0,
                    OrderNumber = orderNumber,
                    Sku = "",
                    Currency = "RUB",
                    Status = OrderStatus.PaymentFailed,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
            }

            order.Status = OrderStatus.PaymentFailed;
            order.UpdatedAt = DateTime.UtcNow;
            order.Version++;
            await AddWebhookIdempotencyKey(order, eventId);
            await _dbContext.SaveChangesAsync();
            return order;
        }
        finally
        {
            eventLock.Release();
        }
    }

    private async Task AddWebhookIdempotencyKey(Order order, string eventId)
    {
        var exists = await _dbContext.Set<IdempotencyKey>()
            .AsNoTracking()
            .AnyAsync(x => x.KeyType == "webhook" && x.KeyValue == eventId);
        if (!exists)
        {
            await _dbContext.AddAsync(new IdempotencyKey
            {
                KeyType = "webhook",
                KeyValue = eventId,
                OrderId = order.Id,
                Order = order,
                ResponseData = "{\"status\":\"already_processed\"}",
                CreatedAt = DateTime.UtcNow
            });
            await _dbContext.SaveChangesAsync();
        }
    }

    public async Task<bool> DeliverOrder(int orderId)
    {
        var orderLock = OrderLocks.GetOrAdd(orderId, _ => new SemaphoreSlim(1, 1));
        await orderLock.WaitAsync();
        try
        {
            var order = await _dbContext.Set<Order>()
                .FirstOrDefaultAsync(o => o.Id == orderId);
            if (order == null)
            {
                _logger.LogError("Order {OrderId} not found", orderId);
                return false;
            }
            if (order.Status == OrderStatus.Delivered)
            {
                return true;
            }
            if (order.Status != OrderStatus.Paid &&
                order.Status != OrderStatus.OutOfStock &&
                order.Status != OrderStatus.DeliveryFailed)
            {
                return false;
            }

            order.Status = OrderStatus.Delivering;
            order.Version++;
            order.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();

            var requestId = $"req_{order.OrderNumber}-1";
            var code = await _providerService.GetDeliverCode(requestId, order.Sku, order.OrderNumber);
            if (string.IsNullOrWhiteSpace(code))
            {
                order.Status = OrderStatus.DeliveryFailed;
                order.UpdatedAt = DateTime.UtcNow;
                order.Version++;
                await _dbContext.SaveChangesAsync();
                return false;
            }

            var key = await _dbContext.Set<ProductKey>()
                .FirstOrDefaultAsync(k => k.Code == code &&
                                          k.Status == KeyStatus.Available);
            if (key is null)
            {
                var alreadyUsed = await _dbContext.Set<ProductKey>()
                    .FirstOrDefaultAsync(k => k.Code == code &&
                                              k.Status == KeyStatus.Used &&
                                              k.ReservedOrderId == order.Id);
                if (alreadyUsed is null)
                {
                    order.Status = OrderStatus.OutOfStock;
                    order.UpdatedAt = DateTime.UtcNow;
                    order.Version++;
                    await _dbContext.SaveChangesAsync();
                    return false;
                }
                key = alreadyUsed;
            }
            else
            {
                key.Status = KeyStatus.Used;
                key.ReservedOrderId = order.Id;
            }

            order.DeliveredCode = key.Code;
            order.Status = OrderStatus.Delivered;
            order.UpdatedAt = DateTime.UtcNow;
            order.Version++;
            await _dbContext.SaveChangesAsync();
            _logger.LogInformation("Order {OrderNumber} delivered with code {Code}", order.OrderNumber, key.Code);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delivery failed for order {OrderId}", orderId);
            var order = await _dbContext.Set<Order>().FirstOrDefaultAsync(o => o.Id == orderId);
            if (order is not null && order.Status == OrderStatus.Delivering)
            {
                order.Status = OrderStatus.DeliveryFailed;
                order.UpdatedAt = DateTime.UtcNow;
                order.Version++;
                await _dbContext.SaveChangesAsync();
            }
            return false;
        }
        finally
        {
            orderLock.Release();
        }
    }

    private async Task RecordMoneyOperation(Order order, string operationType, decimal amount)
    {
        var balance = await _dbContext.Set<MoneyOperation>()
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => m.BalanceAfter)
            .FirstOrDefaultAsync();

        var operation = new MoneyOperation
        {
            OrderId = order.Id,
            Order = order,
            OperationType = operationType,
            Amount = amount,
            Currency = order.Currency,
            BalanceBefore = balance,
            BalanceAfter = balance + amount,
            CreatedAt = DateTime.UtcNow
        };

        await _dbContext.AddAsync(operation);
    }

    private static decimal GetPriceForSku(string sku)
    {
        return sku switch
        {
            "STEAM-TOPUP-500" => 500,
            "STEAM-TOPUP-1000" => 1000,
            "STEAM-TOPUP-2500" => 2500,
            "KEY-CS2-PRIME" => 1290,
            "KEY-GTA5" => 1990,
            "KEY-EFT" => 3490,
            "SUB-DISCORD-1M" => 399,
            "SUB-YT-3M" => 1490,
            "SUB-SPOTIFY-1M" => 299,
            "GIFT-PSN-1000" => 1000,
            "GIFT-XBOX-1500" => 1500,
            "GIFT-ROBLOX-800" => 890,
            _ => 0
        };
    }
}