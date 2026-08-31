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