namespace GameStore.Entities;

public class MoneyOperation
{
    public int Id { get; set; }
    
    public int OrderId { get; set; }
    
    public required Order Order { get; set; }
    
    public required string OperationType { get; set; }
    
    public decimal Amount { get; set; }
    
    public required string Currency { get; set; }
    
    public decimal BalanceBefore { get; set; }
    
    public decimal BalanceAfter { get; set; }
    
    public DateTime CreatedAt { get; set; }
}