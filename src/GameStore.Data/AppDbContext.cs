using GameStore.Entities;
using Microsoft.EntityFrameworkCore;

namespace GameStore.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MoneyOperation>()
            .ToTable("MoneyOperation");
        modelBuilder.Entity<MoneyOperation>()
            .HasIndex(x => new { x.OrderId, x.CreatedAt });

        modelBuilder.Entity<Order>()
            .Property(x => x.Status)
            .HasConversion<string>();

        modelBuilder.Entity<IdempotencyKey>()
            .HasIndex(x => new { x.KeyType, x.KeyValue })
            .IsUnique();

        modelBuilder.Entity<ProductKey>()
            .HasIndex(x => new { x.Sku, x.Status });

        modelBuilder.Entity<ProductKey>()
            .HasIndex(x => x.Code)
            .IsUnique();

        var order = modelBuilder.Entity<Order>();
        order.ToTable("Order");
        order.Property(x => x.Version)
            .IsConcurrencyToken();
        
        var productKey = modelBuilder.Entity<ProductKey>();

        productKey.ToTable("ProductKey");

        var idempotencyKey = modelBuilder.Entity<IdempotencyKey>();

        idempotencyKey.ToTable("IdempotencyKey");

        idempotencyKey.Property(x => x.ResponseData).HasColumnType("jsonb");
    }
}