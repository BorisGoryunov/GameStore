namespace GameStore.Entities.Enums;

public enum OrderStatus
{
    None = 0,
    Created = 1,
    Paid = 2,
    Delivering = 3,
    Delivered = 4,
    PaymentFailed = 5,
    OutOfStock = 6,
    DeliveryFailed = 7
}