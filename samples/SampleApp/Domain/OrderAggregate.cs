using Marten.Events;

namespace SampleApp.Domain;

/// <summary>
/// Order aggregate demonstrating event sourcing with the analytics library
/// </summary>
public class Order
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public List<OrderItem> Items { get; set; } = new();
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public decimal TotalAmount { get; set; }
    public DateTime PlacedAt { get; set; }
    public DateTime? ShippedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ShippingAddress { get; set; }
    public string? TrackingNumber { get; set; }
    public DateTime LastModified { get; set; } = DateTime.UtcNow;

    // Event sourcing methods
    public static Order Create(Guid orderId, Guid customerId, List<OrderItem> items, string shippingAddress)
    {
        return new Order().Apply(new OrderPlaced
        {
            OrderId = orderId,
            CustomerId = customerId,
            Items = items,
            TotalAmount = items.Sum(i => i.Price * i.Quantity),
            PlacedAt = DateTime.UtcNow,
            ShippingAddress = shippingAddress
        });
    }

    public void Ship(string trackingNumber)
    {
        if (Status != OrderStatus.Pending)
            throw new InvalidOperationException($"Cannot ship order in status {Status}");
            
        Apply(new OrderShipped
        {
            OrderId = Id,
            TrackingNumber = trackingNumber,
            ShippedAt = DateTime.UtcNow
        });
    }

    public void Complete()
    {
        if (Status != OrderStatus.Shipped)
            throw new InvalidOperationException($"Cannot complete order in status {Status}");
            
        Apply(new OrderCompleted
        {
            OrderId = Id,
            CompletedAt = DateTime.UtcNow
        });
    }

    public void Cancel(string reason)
    {
        if (Status == OrderStatus.Completed)
            throw new InvalidOperationException("Cannot cancel completed order");
            
        Apply(new OrderCancelled
        {
            OrderId = Id,
            Reason = reason,
            CancelledAt = DateTime.UtcNow
        });
    }

    // Apply event methods for event sourcing
    public Order Apply(OrderPlaced @event)
    {
        Id = @event.OrderId;
        CustomerId = @event.CustomerId;
        Items = @event.Items.ToList();
        TotalAmount = @event.TotalAmount;
        PlacedAt = @event.PlacedAt;
        ShippingAddress = @event.ShippingAddress;
        Status = OrderStatus.Pending;
        LastModified = @event.PlacedAt;
        return this;
    }

    public void Apply(OrderShipped @event)
    {
        Status = OrderStatus.Shipped;
        ShippedAt = @event.ShippedAt;
        TrackingNumber = @event.TrackingNumber;
        LastModified = @event.ShippedAt;
    }

    public void Apply(OrderCompleted @event)
    {
        Status = OrderStatus.Completed;
        CompletedAt = @event.CompletedAt;
        LastModified = @event.CompletedAt;
    }

    public void Apply(OrderCancelled @event)
    {
        Status = OrderStatus.Cancelled;
        LastModified = @event.CancelledAt;
    }
}

public class OrderItem
{
    public string ProductId { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal Price { get; set; }
}

public enum OrderStatus
{
    Pending,
    Shipped,
    Completed,
    Cancelled
}

/// <summary>
/// Customer aggregate for demonstration
/// </summary>
public class Customer
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public Address Address { get; set; } = new();
    public DateTime RegisteredAt { get; set; }
    public CustomerStatus Status { get; set; } = CustomerStatus.Active;
    public decimal TotalOrderValue { get; set; }
    public int TotalOrderCount { get; set; }
    public DateTime LastModified { get; set; } = DateTime.UtcNow;

    public static Customer Create(Guid customerId, string firstName, string lastName, 
        string email, string phone, Address address)
    {
        return new Customer().Apply(new CustomerRegistered
        {
            CustomerId = customerId,
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            Phone = phone,
            Address = address,
            RegisteredAt = DateTime.UtcNow
        });
    }

    public void UpdateProfile(string firstName, string lastName, string phone, Address address)
    {
        Apply(new CustomerProfileUpdated
        {
            CustomerId = Id,
            FirstName = firstName,
            LastName = lastName,
            Phone = phone,
            Address = address,
            UpdatedAt = DateTime.UtcNow
        });
    }

    public Customer Apply(CustomerRegistered @event)
    {
        Id = @event.CustomerId;
        FirstName = @event.FirstName;
        LastName = @event.LastName;
        Email = @event.Email;
        Phone = @event.Phone;
        Address = @event.Address;
        RegisteredAt = @event.RegisteredAt;
        Status = CustomerStatus.Active;
        LastModified = @event.RegisteredAt;
        return this;
    }

    public void Apply(CustomerProfileUpdated @event)
    {
        FirstName = @event.FirstName;
        LastName = @event.LastName;
        Phone = @event.Phone;
        Address = @event.Address;
        LastModified = @event.UpdatedAt;
    }

    public void Apply(OrderPlaced @event)
    {
        // Update customer statistics when an order is placed
        TotalOrderCount++;
        TotalOrderValue += @event.TotalAmount;
        LastModified = @event.PlacedAt;
    }
}

public class Address
{
    public string Street { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string ZipCode { get; set; } = string.Empty;
    public string Country { get; set; } = "USA";
}

public enum CustomerStatus
{
    Active,
    Inactive,
    Suspended
}

