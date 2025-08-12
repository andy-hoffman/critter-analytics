using Marten.Events.Aggregation;
using Marten.Events.Projections;

namespace SampleApp.Domain;

/// <summary>
/// Marten projections that create read models from events
/// These projections will be included in analytics exports
/// </summary>

/// <summary>
/// Order summary projection for quick order lookups
/// </summary>
public class OrderSummaryProjection : SingleStreamProjection<OrderSummary, Guid>
{
    public OrderSummaryProjection()
    {
        CreateEvent<OrderPlaced>((OrderPlaced @event) =>
        {
            return new OrderSummary
            {
                Id = @event.OrderId,
                CustomerId = @event.CustomerId,
                TotalAmount = @event.TotalAmount,
                Status = "Pending",
                PlacedAt = @event.PlacedAt,
                ItemCount = @event.Items.Count,
                LastModified = @event.PlacedAt
            };
        });

        ProjectEvent<OrderShipped>((OrderSummary summary, OrderShipped @event) =>
        {
            summary.Status = "Shipped";
            summary.ShippedAt = @event.ShippedAt;
            summary.TrackingNumber = @event.TrackingNumber;
            summary.LastModified = @event.ShippedAt;
        });

        ProjectEvent<OrderCompleted>((OrderSummary summary, OrderCompleted @event) =>
        {
            summary.Status = "Completed";
            summary.CompletedAt = @event.CompletedAt;
            summary.LastModified = @event.CompletedAt;
        });

        ProjectEvent<OrderCancelled>((OrderSummary summary, OrderCancelled @event) =>
        {
            summary.Status = "Cancelled";
            summary.CancelReason = @event.Reason;
            summary.LastModified = @event.CancelledAt;
        });
    }
}

public class OrderSummary
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime PlacedAt { get; set; }
    public DateTime? ShippedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? TrackingNumber { get; set; }
    public string? CancelReason { get; set; }
    public int ItemCount { get; set; }
    public DateTime LastModified { get; set; }
}

/// <summary>
/// Customer summary projection for customer analytics
/// </summary>
public class CustomerSummaryProjection : SingleStreamProjection<CustomerSummary, Guid>
{
    public CustomerSummaryProjection()
    {
        CreateEvent<CustomerRegistered>((CustomerRegistered @event) =>
        {
            return new CustomerSummary
            {
                Id = @event.CustomerId,
                FirstName = @event.FirstName,
                LastName = @event.LastName,
                Email = @event.Email,
                Phone = @event.Phone,
                RegisteredAt = @event.RegisteredAt,
                Status = "Active",
                TotalOrderValue = 0,
                TotalOrderCount = 0,
                LastModified = @event.RegisteredAt
            };
        });

        ProjectEvent<CustomerProfileUpdated>((CustomerSummary summary, CustomerProfileUpdated @event) =>
        {
            summary.FirstName = @event.FirstName;
            summary.LastName = @event.LastName;
            summary.Phone = @event.Phone;
            summary.LastModified = @event.UpdatedAt;
        });
    }
}

public class CustomerSummary
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public DateTime RegisteredAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal TotalOrderValue { get; set; }
    public int TotalOrderCount { get; set; }
    public DateTime? LastOrderDate { get; set; }
    public DateTime LastModified { get; set; }
}

/// <summary>
/// Daily order metrics data for analytics
/// </summary>
public class DailyOrderMetrics
{
  public string Id { get; set; } = string.Empty;
  public DateTime Date { get; set; }
  public int OrderCount { get; set; }
  public decimal TotalRevenue { get; set; }
  public decimal AverageOrderValue { get; set; }
  public int ShippedOrderCount { get; set; }
  public int CompletedOrderCount { get; set; }
  public int CancelledOrderCount { get; set; }
  public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Daily order metrics projection for time-series analytics
/// This creates daily aggregate data that's perfect for analytics export
/// </summary>
public class DailyOrderMetricsProjection : MultiStreamProjection<DailyOrderMetrics, string>
{
    public DailyOrderMetricsProjection()
    {
        Identity<OrderPlaced>(e => e.PlacedAt.ToString("yyyy-MM-dd"));
        Identity<OrderShipped>(e => e.ShippedAt.ToString("yyyy-MM-dd"));
        Identity<OrderCompleted>(e => e.CompletedAt.ToString("yyyy-MM-dd"));
        Identity<OrderCancelled>(e => e.CancelledAt.ToString("yyyy-MM-dd"));

        CreateEvent<OrderPlaced>((OrderPlaced @event) =>
        {
            var date = @event.PlacedAt.Date;
            return new DailyOrderMetrics
            {
                Id = date.ToString("yyyy-MM-dd"),
                Date = date,
                OrderCount = 1,
                TotalRevenue = @event.TotalAmount,
                AverageOrderValue = @event.TotalAmount,
                ShippedOrderCount = 0,
                CompletedOrderCount = 0,
                CancelledOrderCount = 0,
                LastUpdated = DateTime.UtcNow
            };
        });

        ProjectEvent<OrderPlaced>((DailyOrderMetrics metrics, OrderPlaced @event) =>
        {
            metrics.OrderCount++;
            metrics.TotalRevenue += @event.TotalAmount;
            metrics.AverageOrderValue = metrics.TotalRevenue / metrics.OrderCount;
            metrics.LastUpdated = DateTime.UtcNow;
        });

        ProjectEvent<OrderShipped>((DailyOrderMetrics metrics, OrderShipped @event) =>
        {
            metrics.ShippedOrderCount++;
            metrics.LastUpdated = DateTime.UtcNow;
        });

        ProjectEvent<OrderCompleted>((DailyOrderMetrics metrics, OrderCompleted @event) =>
        {
            metrics.CompletedOrderCount++;
            metrics.LastUpdated = DateTime.UtcNow;
        });

        ProjectEvent<OrderCancelled>((DailyOrderMetrics metrics, OrderCancelled @event) =>
        {
            metrics.CancelledOrderCount++;
            metrics.LastUpdated = DateTime.UtcNow;
        });
    }
}

/// <summary>
/// Product performance projection for product analytics
/// </summary>
public class ProductPerformanceProjection : MultiStreamProjection<ProductPerformance, string>
{
    public ProductPerformanceProjection()
    {
        Identity<OrderPlaced>(e => ExtractProductId(e));

        ProjectEvent<OrderPlaced>((performance, @event) =>
        {
            foreach (var item in @event.Items)
            {
                if (performance.ProductId == item.ProductId)
                {
                    performance.TotalQuantitySold += item.Quantity;
                    performance.TotalRevenue += item.Price * item.Quantity;
                    performance.OrderCount++;
                    performance.LastSaleDate = @event.PlacedAt;
                    performance.LastUpdated = DateTime.UtcNow;
                }
            }
        });
    }

    private static string ExtractProductId(OrderPlaced orderPlaced)
    {
        // This is a simplified approach - in reality you'd want separate projections per product
        return orderPlaced.Items.FirstOrDefault()?.ProductId ?? "unknown";
    }
}

public class ProductPerformance
{
    public string Id { get; set; } = string.Empty;
    public string ProductId { get; set; } = string.Empty;
    public int TotalQuantitySold { get; set; }
    public decimal TotalRevenue { get; set; }
    public int OrderCount { get; set; }
    public decimal AverageOrderQuantity => OrderCount > 0 ? (decimal)TotalQuantitySold / OrderCount : 0;
    public decimal AverageOrderValue => OrderCount > 0 ? TotalRevenue / OrderCount : 0;
    public DateTime? LastSaleDate { get; set; }
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Customer order history projection for customer analytics
/// </summary>
public class CustomerOrderHistoryProjection : MultiStreamProjection<CustomerOrderHistory, Guid>
{
    public CustomerOrderHistoryProjection()
    {
        Identity<OrderPlaced>(e => e.CustomerId);
        Identity<OrderCompleted>(e => GetCustomerIdFromOrder(e.OrderId));
        Identity<OrderCancelled>(e => GetCustomerIdFromOrder(e.OrderId));
    }

    private static Guid GetCustomerIdFromOrder(Guid orderId)
    {
        // In a real projection, you'd lookup the customer ID from the order
        // This is simplified for demonstration
        return Guid.Empty;
    }
}

public class CustomerOrderHistory
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public int TotalOrderCount { get; set; }
    public decimal TotalOrderValue { get; set; }
    public int CompletedOrderCount { get; set; }
    public int CancelledOrderCount { get; set; }
    public decimal AverageOrderValue => TotalOrderCount > 0 ? TotalOrderValue / TotalOrderCount : 0;
    public DateTime? FirstOrderDate { get; set; }
    public DateTime? LastOrderDate { get; set; }
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
}