using GameStore.Entities.Enums;

namespace GameStore.Entities;

public class ProductKey
{
    public int Id { get; set; }
    
    public required string Sku { get; set; }
    
    public required string Code { get; set; }
    
    public required KeyStatus Status { get; set; }

    public int? ReservedOrderId { get; set; }
    
    public DateTime CreatedAt { get; set; }    
}