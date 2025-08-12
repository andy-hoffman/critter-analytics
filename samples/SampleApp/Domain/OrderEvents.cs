namespace SampleApp.Domain;

/// <summary>
/// Domain events for the Order aggregate
/// These events will be captured by the analytics library for export
/// </summary>

public record OrderPlaced
{
    public Guid OrderId { get; init; }
    public Guid CustomerId { get; init; }
    public List<OrderItem> Items { get; init; } = new();
    public decimal TotalAmount { get; init; }
    public DateTime PlacedAt { get; init; }
    public string ShippingAddress { get; init; } = string.Empty;
}

public record OrderShipped
{
    public Guid OrderId { get; init; }
    public string TrackingNumber { get; init; } = string.Empty;
    public DateTime ShippedAt { get; init; }
}

public record OrderCompleted
{
    public Guid OrderId { get; init; }
    public DateTime CompletedAt { get; init; }
}

public record OrderCancelled
{
    public Guid OrderId { get; init; }
    public string Reason { get; init; } = string.Empty;
    public DateTime CancelledAt { get; init; }
}

/// <summary>
/// Domain events for the Customer aggregate
/// </summary>

public record CustomerRegistered
{
    public Guid CustomerId { get; init; }
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Phone { get; init; } = string.Empty;
    public Address Address { get; init; } = new();
    public DateTime RegisteredAt { get; init; }
}

public record CustomerProfileUpdated
{
    public Guid CustomerId { get; init; }
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
    public string Phone { get; init; } = string.Empty;
    public Address Address { get; init; } = new();
    public DateTime UpdatedAt { get; init; }
}

/// <summary>
/// Product-related events for richer data
/// </summary>

public record ProductCreated
{
    public string ProductId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public decimal Price { get; init; }
    public string Category { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
}

public record ProductPriceChanged
{
    public string ProductId { get; init; } = string.Empty;
    public decimal OldPrice { get; init; }
    public decimal NewPrice { get; init; }
    public DateTime ChangedAt { get; init; }
}

/// <summary>
/// Inventory-related events
/// </summary>

public record InventoryUpdated
{
    public string ProductId { get; init; } = string.Empty;
    public int OldQuantity { get; init; }
    public int NewQuantity { get; init; }
    public string Reason { get; init; } = string.Empty;
    public DateTime UpdatedAt { get; init; }
}

public record LowInventoryAlert
{
    public string ProductId { get; init; } = string.Empty;
    public int CurrentQuantity { get; init; }
    public int ThresholdQuantity { get; init; }
    public DateTime AlertedAt { get; init; }
}

/// <summary>
/// Payment-related events
/// </summary>

public record PaymentProcessed
{
    public Guid OrderId { get; init; }
    public Guid PaymentId { get; init; }
    public decimal Amount { get; init; }
    public string PaymentMethod { get; init; } = string.Empty;
    public string TransactionId { get; init; } = string.Empty;
    public DateTime ProcessedAt { get; init; }
}

public record PaymentFailed
{
    public Guid OrderId { get; init; }
    public Guid PaymentId { get; init; }
    public decimal Amount { get; init; }
    public string PaymentMethod { get; init; } = string.Empty;
    public string FailureReason { get; init; } = string.Empty;
    public DateTime FailedAt { get; init; }
}

public record RefundProcessed
{
    public Guid OrderId { get; init; }
    public Guid RefundId { get; init; }
    public decimal Amount { get; init; }
    public string Reason { get; init; } = string.Empty;
    public DateTime ProcessedAt { get; init; }
}

/// <summary>
/// Analytics-specific events for tracking user behavior
/// </summary>

public record UserSessionStarted
{
    public Guid SessionId { get; init; }
    public Guid? CustomerId { get; init; }
    public string IpAddress { get; init; } = string.Empty;
    public string UserAgent { get; init; } = string.Empty;
    public DateTime StartedAt { get; init; }
}

public record UserSessionEnded
{
    public Guid SessionId { get; init; }
    public TimeSpan Duration { get; init; }
    public int PageViews { get; init; }
    public DateTime EndedAt { get; init; }
}

public record ProductViewed
{
    public Guid SessionId { get; init; }
    public Guid? CustomerId { get; init; }
    public string ProductId { get; init; } = string.Empty;
    public DateTime ViewedAt { get; init; }
}

public record CartItemAdded
{
    public Guid SessionId { get; init; }
    public Guid? CustomerId { get; init; }
    public string ProductId { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public DateTime AddedAt { get; init; }
}

public record CartAbandoned
{
    public Guid SessionId { get; init; }
    public Guid? CustomerId { get; init; }
    public List<OrderItem> Items { get; init; } = new();
    public decimal TotalValue { get; init; }
    public DateTime AbandonedAt { get; init; }
}