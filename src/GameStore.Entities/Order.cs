using GameStore.Entities.Enums;

namespace GameStore.Entities;

public class Order
{
    public int Id { get; set; }
    
    public required string OrderNumber { get; set; }
    
    public required string Sku { get; set; }
    
    public decimal Price { get; set; }
    
    public required string Currency { get; set; }
    
    public required OrderStatus Status { get; set; }
    
    public int Version { get; set; }
    
    public string? DeliveredCode { get; set; }
    
    public DateTime CreatedAt { get; set; }
    
    public DateTime UpdatedAt { get; set; }    
}