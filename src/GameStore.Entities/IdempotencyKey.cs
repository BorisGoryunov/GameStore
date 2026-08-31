namespace GameStore.Entities;

public class IdempotencyKey
{
    public int Id { get; set; }
    
    public string KeyType { get; set; }
    
    public string KeyValue { get; set; }
    
    public int OrderId { get; set; }
    
    public Order Order { get; set; }
    
    public string ResponseData { get; set; }
    
    public DateTime CreatedAt { get; set; }
}