using System.Transactions;
using GameStore.Data;
using GameStore.Entities;
using GameStore.Entities.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GameStore.App.Services;

public class OrderService
{
    private readonly AppDbContext _dbContext;
    private readonly ILogger<OrderService> _logger;
    private readonly ProviderService _providerService;
    private readonly SemaphoreSlim _orderLocks = new SemaphoreSlim(1, 100);

    public OrderService(AppDbContext dbContext, ILogger<OrderService> logger, ProviderService providerService)
    {
        _dbContext = dbContext;
        _logger = logger;
        _providerService = providerService;
    }

    public async Task<Order> CreateOrder(string sku)
    {
        var order = new Order
        {
            OrderNumber = $"ORD-{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x8}-{Random.Shared.Next(1000, 9999)}",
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
        return order;
    }

    public async Task<Order?> GetOrder(int orderId)
    {
        return await _dbContext.Set<Order>().FindAsync(orderId);
    }

    public async Task<Order> ProcessPayment(string eventId, string orderNumber, decimal amount, string currency)
    {
        var existingKey = await _dbContext.Set<IdempotencyKey>()
            .Where(x => x.KeyType == "webhook")
            .Where(x => x.KeyValue == eventId)
            .FirstOrDefaultAsync();

        if (existingKey is not null)
        {
            _logger.LogWarning("Duplicate webhook {EventId} ignored", eventId);

            var existingOrder = await _dbContext.Set<Order>()
                .FirstOrDefaultAsync(x => x.OrderNumber == orderNumber);

            return existingOrder ?? throw new InvalidOperationException("Order not found");
        }

        using var scope = new TransactionScope(TransactionScopeOption.Required, new TransactionOptions
            {
                IsolationLevel = IsolationLevel.Serializable,
                Timeout = TimeSpan.FromSeconds(30)
            },
            TransactionScopeAsyncFlowOption.Enabled);

        var order = await _dbContext.Set<Order>()
            .FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);

        if (order == null)
        {
            throw new InvalidOperationException($"Order {orderNumber} not found");
        }

        // Проверяем финальные статусы
        if (order.Status is OrderStatus.Delivered or OrderStatus.PaymentFailed)
        {
            _logger.LogWarning("Order {OrderNumber} already in final state {Status}", orderNumber, order.Status);
            return order;
        }

        // Оптимистичная блокировка: проверяем версию
        //var currentVersion = order.Version;

        if (order.Status == OrderStatus.Created)
        {
            order.Status = OrderStatus.Paid;
            order.Version++;
            order.UpdatedAt = DateTime.UtcNow;

            // Сохраняем запись идемпотентности
            await _dbContext.AddAsync(new IdempotencyKey
            {
                KeyType = "webhook",
                KeyValue = eventId,
                OrderId = order.Id,
                ResponseData = "{\"status\":\"processed\"}",
                CreatedAt = DateTime.UtcNow
            });

            // Записываем денежную операцию
            await RecordMoneyOperation(order, "payment_received", amount);

            await _dbContext.SaveChangesAsync();
            scope.Complete();

            _logger.LogInformation("Payment processed for order {OrderNumber}", orderNumber);

            // Запускаем выдачу в фоновом режиме (не блокируем вебхук)
            _ = Task.Run(async () => await DeliverOrder(order.Id));
        }
        else if (order.Status is OrderStatus.Paid or OrderStatus.Delivering)
        {
            // Заказ уже оплачен, просто подтверждаем идемпотентность
            await _dbContext.AddAsync(new IdempotencyKey
            {
                KeyType = "webhook",
                KeyValue = eventId,
                OrderId = order.Id,
                ResponseData = "{\"status\":\"already_processed\"}",
                CreatedAt = DateTime.UtcNow
            });
            await _dbContext.SaveChangesAsync();
            scope.Complete();
        }
        else if (order.Status is OrderStatus.OutOfStock or OrderStatus.DeliveryFailed)
        {
            // Для восстановимых статусов - пробуем выдать снова
            _ = Task.Run(async () => await DeliverOrder(order.Id));
        }

        return order;
    }

    private async Task<bool> DeliverOrder(int orderId)
    {
        // Используем lock по order_id для предотвращения параллельной выдачи
        var lockKey = $"deliver_{orderId}";
        var lockTaken = false;

        try
        {
            await _orderLocks.WaitAsync(TimeSpan.FromSeconds(5));
            lockTaken = true;

            using var scope = new TransactionScope(
                TransactionScopeOption.Required,
                new TransactionOptions
                {
                    IsolationLevel = IsolationLevel.ReadCommitted,
                    Timeout = TimeSpan.FromSeconds(60)
                },
                TransactionScopeAsyncFlowOption.Enabled
            );

            var order = await _dbContext.Set<Order>()
                .FirstOrDefaultAsync(o => o.Id == orderId);

            if (order == null)
            {
                _logger.LogError("Order {OrderId} not found", orderId);
                return false;
            }

            // Проверяем, не финальный ли статус
            if (order.Status == OrderStatus.Delivered)
            {
                _logger.LogWarning("Order {OrderNumber} already delivered", order.OrderNumber);
                return true;
            }

            if (order.Status != OrderStatus.Paid &&
                order.Status != OrderStatus.OutOfStock &&
                order.Status != OrderStatus.DeliveryFailed)
            {
                _logger.LogWarning("Order {OrderNumber} not in deliverable state: {Status}",
                    order.OrderNumber, order.Status);
                return false;
            }

            // Обновляем статус на Delivering
            order.Status = OrderStatus.Delivering;
            order.Version++;
            order.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();

            // Пытаемся получить код у поставщика
            var requestId = $"req_{order.OrderNumber}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

            try
            {
                var code = await _providerService.GetDeliverCode(
                    requestId,
                    order.Sku,
                    order.OrderNumber);

                if (!string.IsNullOrEmpty(code))
                {
                    // Успешно получили код
                    order.DeliveredCode = code;
                    order.Status = OrderStatus.Delivered;
                    order.Version++;
                    order.UpdatedAt = DateTime.UtcNow;

                    // Отмечаем ключ как использованный
                    var key = await _dbContext.Set<ProductKey>()
                        .FirstOrDefaultAsync(k => k.Code == code);
                    
                    if (key != null)
                    {
                        key.Status = KeyStatus.Used;
                        key.ReservedOrderId = order.Id;
                    }

                    await _dbContext.SaveChangesAsync();
                    scope.Complete();

                    _logger.LogInformation("Order {OrderNumber} delivered with code: {Code}",
                        order.OrderNumber, code);
                    return true;
                }
            }
            catch (TimeoutException)
            {
                // Таймаут - поставщик мог успеть выдать код
                _logger.LogWarning("Timeout for order {OrderNumber}, checking if code was issued",
                    order.OrderNumber);

                // Проверяем статус у поставщика
                var status = await _providerService.GetDeliveryStatus(requestId);
                
                if (status == "delivered")
                {
                    // Получаем выданный код
                    var code = await _providerService.GetDeliveredCode(requestId);
                    
                    if (!string.IsNullOrEmpty(code))
                    {
                        order.DeliveredCode = code;
                        order.Status = OrderStatus.Delivered;
                        order.Version++;
                        order.UpdatedAt = DateTime.UtcNow;

                        var key = await _dbContext.Set<ProductKey>()
                            .FirstOrDefaultAsync(k => k.Code == code);
                        
                        if (key != null)
                        {
                            key.Status = KeyStatus.Used;
                            key.ReservedOrderId = order.Id;
                        }

                        await _dbContext.SaveChangesAsync();
                        scope.Complete();

                        _logger.LogInformation("Order {OrderNumber} delivered after timeout check",
                            order.OrderNumber);
                        
                        return true;
                    }
                }

                // Действительно таймаут, но код не выдан - пробуем fallback
                _logger.LogWarning("Provider timeout for order {OrderNumber}, trying fallback",
                    order.OrderNumber);

                // Пробуем fallback
                var fallbackCode = await _providerService.GetDeliverCodeWithFallback(
                    requestId,
                    order.Sku,
                    order.OrderNumber);

                if (!string.IsNullOrEmpty(fallbackCode))
                {
                    order.DeliveredCode = fallbackCode;
                    order.Status = OrderStatus.Delivered;
                    order.Version++;
                    order.UpdatedAt = DateTime.UtcNow;

                    var key = await _dbContext.Set<ProductKey>()
                        .FirstOrDefaultAsync(k => k.Code == fallbackCode);
                    
                    if (key != null)
                    {
                        key.Status = KeyStatus.Used;
                        key.ReservedOrderId = order.Id;
                    }

                    await _dbContext.SaveChangesAsync();
                    scope.Complete();
                    return true;
                }
            }
            catch (ProviderException ex) when (ex.IsOutOfStock)
            {
                // Нет в наличии
                order.Status = OrderStatus.OutOfStock;
                order.Version++;
                order.UpdatedAt = DateTime.UtcNow;
                await _dbContext.SaveChangesAsync();
                scope.Complete();

                _logger.LogWarning("Out of stock for order {OrderNumber}", order.OrderNumber);
                return false;
            }
            catch (Exception ex)
            {
                // Другие ошибки
                order.Status = OrderStatus.DeliveryFailed;
                order.Version++;
                order.UpdatedAt = DateTime.UtcNow;
                await _dbContext.SaveChangesAsync();
                scope.Complete();

                _logger.LogError(ex, "Delivery failed for order {OrderNumber}", order.OrderNumber);
                return false;
            }

            return false;
        }
        finally
        {
            if (lockTaken)
            {
                _orderLocks.Release();
            }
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