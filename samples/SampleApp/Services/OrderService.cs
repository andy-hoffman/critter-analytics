using Marten;
using SampleApp.Domain;

namespace SampleApp.Services;

/// <summary>
/// Business logic service for order operations
/// Demonstrates how the analytics library captures events from business operations
/// </summary>
public class OrderService
{
    private readonly IDocumentStore _documentStore;
    private readonly ILogger<OrderService> _logger;

    public OrderService(IDocumentStore documentStore, ILogger<OrderService> logger)
    {
        _documentStore = documentStore;
        _logger = logger;
    }

    /// <summary>
    /// Create a new order
    /// </summary>
    public async Task<CreateOrderResult> CreateOrderAsync(CreateOrderRequest request)
    {
        try
        {
            await using var session = _documentStore.LightweightSession();

            // Verify customer exists
            var customer = await session.LoadAsync<Customer>(request.CustomerId);
            if (customer == null)
            {
                return new CreateOrderResult
                {
                    Success = false,
                    ErrorMessage = "Customer not found"
                };
            }

            // Create order aggregate
            var order = Order.Create(
                Guid.NewGuid(),
                request.CustomerId,
                request.Items,
                request.ShippingAddress);

            // Store the order events (analytics library will capture these)
            session.Events.StartStream<Order>(order.Id, new OrderPlaced
            {
                OrderId = order.Id,
                CustomerId = order.CustomerId,
                Items = order.Items,
                TotalAmount = order.TotalAmount,
                PlacedAt = order.PlacedAt,
                ShippingAddress = order.ShippingAddress ?? ""
            });

            await session.SaveChangesAsync();

            _logger.LogInformation("Order {OrderId} created for customer {CustomerId} with total {TotalAmount:C}",
                order.Id, request.CustomerId, order.TotalAmount);

            return new CreateOrderResult
            {
                Success = true,
                OrderId = order.Id,
                TotalAmount = order.TotalAmount
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating order for customer {CustomerId}", request.CustomerId);
            return new CreateOrderResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Ship an existing order
    /// </summary>
    public async Task<ShipOrderResult> ShipOrderAsync(Guid orderId, string trackingNumber)
    {
        try
        {
            await using var session = _documentStore.LightweightSession();

            // Load order from event stream
            var order = await session.Events.AggregateStreamAsync<Order>(orderId);
            if (order == null)
            {
                return new ShipOrderResult
                {
                    Success = false,
                    ErrorMessage = "Order not found"
                };
            }

            // Ship the order (this will append an OrderShipped event)
            order.Ship(trackingNumber);

            session.Events.Append(orderId, new OrderShipped
            {
                OrderId = orderId,
                TrackingNumber = trackingNumber,
                ShippedAt = DateTime.UtcNow
            });

            await session.SaveChangesAsync();

            _logger.LogInformation("Order {OrderId} shipped with tracking number {TrackingNumber}",
                orderId, trackingNumber);

            return new ShipOrderResult
            {
                Success = true,
                TrackingNumber = trackingNumber,
                ShippedAt = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error shipping order {OrderId}", orderId);
            return new ShipOrderResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Complete an order
    /// </summary>
    public async Task<CompleteOrderResult> CompleteOrderAsync(Guid orderId)
    {
        try
        {
            await using var session = _documentStore.LightweightSession();

            var order = await session.Events.AggregateStreamAsync<Order>(orderId);
            if (order == null)
            {
                return new CompleteOrderResult
                {
                    Success = false,
                    ErrorMessage = "Order not found"
                };
            }

            order.Complete();

            session.Events.Append(orderId, new OrderCompleted
            {
                OrderId = orderId,
                CompletedAt = DateTime.UtcNow
            });

            await session.SaveChangesAsync();

            _logger.LogInformation("Order {OrderId} completed", orderId);

            return new CompleteOrderResult
            {
                Success = true,
                CompletedAt = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error completing order {OrderId}", orderId);
            return new CompleteOrderResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Cancel an order
    /// </summary>
    public async Task<CancelOrderResult> CancelOrderAsync(Guid orderId, string reason)
    {
        try
        {
            await using var session = _documentStore.LightweightSession();

            var order = await session.Events.AggregateStreamAsync<Order>(orderId);
            if (order == null)
            {
                return new CancelOrderResult
                {
                    Success = false,
                    ErrorMessage = "Order not found"
                };
            }

            order.Cancel(reason);

            session.Events.Append(orderId, new OrderCancelled
            {
                OrderId = orderId,
                Reason = reason,
                CancelledAt = DateTime.UtcNow
            });

            await session.SaveChangesAsync();

            _logger.LogInformation("Order {OrderId} cancelled: {Reason}", orderId, reason);

            return new CancelOrderResult
            {
                Success = true,
                CancelledAt = DateTime.UtcNow,
                Reason = reason
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error cancelling order {OrderId}", orderId);
            return new CancelOrderResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Get order details
    /// </summary>
    public async Task<OrderDetails?> GetOrderAsync(Guid orderId)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            // Get order from projection for quick read
            var orderSummary = await session.LoadAsync<OrderSummary>(orderId);
            if (orderSummary == null)
            {
                return null;
            }

            // Get customer info
            var customer = await session.LoadAsync<Customer>(orderSummary.CustomerId);

            return new OrderDetails
            {
                Id = orderSummary.Id,
                CustomerId = orderSummary.CustomerId,
                CustomerName = customer != null ? $"{customer.FirstName} {customer.LastName}" : "Unknown",
                TotalAmount = orderSummary.TotalAmount,
                Status = orderSummary.Status,
                PlacedAt = orderSummary.PlacedAt,
                ShippedAt = orderSummary.ShippedAt,
                CompletedAt = orderSummary.CompletedAt,
                TrackingNumber = orderSummary.TrackingNumber,
                CancelReason = orderSummary.CancelReason,
                ItemCount = orderSummary.ItemCount,
                LastModified = orderSummary.LastModified
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving order {OrderId}", orderId);
            return null;
        }
    }

    /// <summary>
    /// Get orders for a customer
    /// </summary>
    public async Task<List<OrderSummary>> GetCustomerOrdersAsync(Guid customerId, int skip = 0, int take = 50)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            var results = await session.Query<OrderSummary>()
                .Where(o => o.CustomerId == customerId)
                .OrderByDescending(o => o.PlacedAt)
                .Skip(skip)
                .Take(take)
                .ToListAsync();
                
            return results.ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving orders for customer {CustomerId}", customerId);
            return new List<OrderSummary>();
        }
    }

    /// <summary>
    /// Get recent orders across all customers
    /// </summary>
    public async Task<List<OrderSummary>> GetRecentOrdersAsync(int take = 50)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            var results = await session.Query<OrderSummary>()
                .OrderByDescending(o => o.PlacedAt)
                .Take(take)
                .ToListAsync();
                
            return results.ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving recent orders");
            return new List<OrderSummary>();
        }
    }

    /// <summary>
    /// Get order statistics
    /// </summary>
    public async Task<OrderStatistics> GetOrderStatisticsAsync(DateTime? fromDate = null, DateTime? toDate = null)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            fromDate ??= DateTime.UtcNow.AddDays(-30);
            toDate ??= DateTime.UtcNow;

            var orders = await session.Query<OrderSummary>()
                .Where(o => o.PlacedAt >= fromDate && o.PlacedAt <= toDate)
                .ToListAsync();

            return new OrderStatistics
            {
                FromDate = fromDate.Value,
                ToDate = toDate.Value,
                TotalOrders = orders.Count,
                TotalRevenue = orders.Sum(o => o.TotalAmount),
                AverageOrderValue = orders.Any() ? orders.Average(o => o.TotalAmount) : 0,
                PendingOrders = orders.Count(o => o.Status == "Pending"),
                ShippedOrders = orders.Count(o => o.Status == "Shipped"),
                CompletedOrders = orders.Count(o => o.Status == "Completed"),
                CancelledOrders = orders.Count(o => o.Status == "Cancelled"),
                TotalItems = orders.Sum(o => o.ItemCount)
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating order statistics for period {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }
}

// Data Transfer Objects

public class CreateOrderRequest
{
    public Guid CustomerId { get; set; }
    public List<OrderItem> Items { get; set; } = new();
    public string ShippingAddress { get; set; } = string.Empty;
}

public class CreateOrderResult
{
    public bool Success { get; set; }
    public Guid? OrderId { get; set; }
    public decimal TotalAmount { get; set; }
    public string? ErrorMessage { get; set; }
}

public class ShipOrderResult
{
    public bool Success { get; set; }
    public string? TrackingNumber { get; set; }
    public DateTime? ShippedAt { get; set; }
    public string? ErrorMessage { get; set; }
}

public class CompleteOrderResult
{
    public bool Success { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ErrorMessage { get; set; }
}

public class CancelOrderResult
{
    public bool Success { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? Reason { get; set; }
    public string? ErrorMessage { get; set; }
}

public class OrderDetails
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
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

public class OrderStatistics
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int TotalOrders { get; set; }
    public decimal TotalRevenue { get; set; }
    public decimal AverageOrderValue { get; set; }
    public int PendingOrders { get; set; }
    public int ShippedOrders { get; set; }
    public int CompletedOrders { get; set; }
    public int CancelledOrders { get; set; }
    public int TotalItems { get; set; }
}