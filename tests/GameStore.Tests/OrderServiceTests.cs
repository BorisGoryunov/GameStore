using GameStore.App;
using GameStore.App.Services;
using GameStore.Data;
using GameStore.Entities;
using GameStore.Entities.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameStore.Tests;

public class OrderServiceTests
{
    [Fact]
    public async Task CreateOrder_UsesSkuPriceAndCreatedStatus()
    {
        await using var fixture = await TestFixture.CreateAsync();

        var order = await fixture.OrderService.CreateOrder("STEAM-TOPUP-500", "ord-create");

        Assert.Equal(500, order.Price);
        Assert.Equal("RUB", order.Currency);
        Assert.Equal(OrderStatus.Created, order.Status);
    }

    [Fact]
    public async Task ProcessPayment_RejectsAmountMismatch()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.OrderService.CreateOrder("STEAM-TOPUP-500", "ord-mismatch");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.OrderService.ProcessPayment("evt-mismatch", "ord-mismatch", 499, "RUB"));

        var order = await fixture.Db.Set<Order>().SingleAsync(o => o.OrderNumber == "ord-mismatch");
        Assert.Equal(OrderStatus.Created, order.Status);
    }

    [Fact]
    public async Task ProcessPayment_DuplicateWebhookCreatesSingleIdempotencyKey()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.OrderService.CreateOrder("KEY-CS2-PRIME", "ord-race");

        var webhookTasks = Enumerable.Range(1, 50).Select(_ =>
            fixture.OrderService.ProcessPayment("evt-race", "ord-race", 1290, "RUB"));
        await Task.WhenAll(webhookTasks);

        var webhookKeys = await fixture.Db.Set<IdempotencyKey>()
            .CountAsync(k => k.KeyType == "webhook" && k.KeyValue == "evt-race");
        Assert.Equal(1, webhookKeys);
    }

    private sealed class TestFixture : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;

        public AppDbContext Db { get; }
        public OrderService OrderService { get; }

        private TestFixture(ServiceProvider provider, AsyncServiceScope scope)
        {
            _provider = provider;
            _scope = scope;
            Db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            OrderService = scope.ServiceProvider.GetRequiredService<OrderService>();
        }

        public static async Task<TestFixture> CreateAsync()
        {
            var databaseName = Guid.NewGuid().ToString();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppDbContext>(options =>
                options.UseInMemoryDatabase(databaseName));
            services.AddGameStoreApplication();

            var provider = services.BuildServiceProvider();
            var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            return new TestFixture(provider, scope);
        }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
        }
    }
}
