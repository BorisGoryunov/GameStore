namespace GameStore.App;

public class ProviderException : Exception
{
    public bool IsOutOfStock { get; set; }

    public ProviderException(string message, bool isOutOfStock = false)
        : base(message)
    {
        IsOutOfStock = isOutOfStock;
    }
}