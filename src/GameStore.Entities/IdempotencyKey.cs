namespace GameStore.Entities;

public class IdempotencyKey
{
    public int Id { get; set; }
    
    public required string KeyType { get; set; }
    
    public required string KeyValue { get; set; }
    
    public int OrderId { get; set; }
    
    public required Order Order { get; set; }
    
    public required string ResponseData { get; set; }
    
    public DateTime CreatedAt { get; set; }
}