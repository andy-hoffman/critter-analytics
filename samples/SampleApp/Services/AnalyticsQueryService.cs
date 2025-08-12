using Marten;
using SampleApp.Domain;
using SampleApp.Controllers;

namespace SampleApp.Services;

/// <summary>
/// Service for querying analytics data and providing insights
/// Demonstrates how to query data that would be exported by the analytics library
/// </summary>
public class AnalyticsQueryService
{
    private readonly IDocumentStore _documentStore;
    private readonly ILogger<AnalyticsQueryService> _logger;

    public AnalyticsQueryService(IDocumentStore documentStore, ILogger<AnalyticsQueryService> logger)
    {
        _documentStore = documentStore;
        _logger = logger;
    }

    /// <summary>
    /// Get comprehensive data statistics
    /// </summary>
    public async Task<DataStatsResponse> GetDataStatistics()
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            // Get basic counts
            var totalCustomers = await session.Query<Customer>().CountAsync();
            var totalOrders = await session.Query<OrderSummary>().CountAsync();
            
            // Get event statistics
            var events = await session.Events.QueryAllRawEvents()
                .Select(e => new { e.EventTypeName, e.Timestamp })
                .ToListAsync();

            var totalEvents = events.Count;
            var eventCountsByType = events
                .GroupBy(e => e.EventTypeName)
                .ToDictionary(g => g.Key, g => g.Count());

            // Get date range
            var oldestEventDate = events.Any() ? events.Min(e => e.Timestamp).DateTime : (DateTime?)null;
            var newestEventDate = events.Any() ? events.Max(e => e.Timestamp).DateTime : (DateTime?)null;

            // Get revenue
            var totalRevenue = await session.Query<OrderSummary>()
                .Where(o => o.Status != "Cancelled")
                .SumAsync(o => o.TotalAmount);

            // Get aggregate counts by type
            var aggregateCountsByType = new Dictionary<string, int>
            {
                ["Customer"] = totalCustomers,
                ["OrderSummary"] = totalOrders,
                ["CustomerSummary"] = await session.Query<CustomerSummary>().CountAsync(),
                ["DailyOrderMetrics"] = await session.Query<DailyOrderMetrics>().CountAsync()
            };

            return new DataStatsResponse
            {
                TotalCustomers = totalCustomers,
                TotalOrders = totalOrders,
                TotalEvents = totalEvents,
                TotalRevenue = totalRevenue,
                OldestEventDate = oldestEventDate,
                NewestEventDate = newestEventDate,
                EventCountsByType = eventCountsByType,
                AggregateCountsByType = aggregateCountsByType
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving data statistics");
            throw;
        }
    }

    /// <summary>
    /// Get daily order metrics (time-series data)
    /// </summary>
    public async Task<List<DailyOrderMetrics>> GetDailyOrderMetrics(DateTime fromDate, DateTime toDate)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            var results = await session.Query<DailyOrderMetrics>()
                .Where(m => m.Date >= fromDate.Date && m.Date <= toDate.Date)
                .OrderBy(m => m.Date)
                .ToListAsync();
            
            return results.ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving daily order metrics for {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }

    /// <summary>
    /// Get event stream data for analytics
    /// </summary>
    public async Task<List<EventStreamItem>> GetEventStream(DateTime fromDate, DateTime toDate, int take = 1000)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            var events = await session.Events.QueryAllRawEvents()
                .Where(e => e.Timestamp >= fromDate && e.Timestamp <= toDate)
                .OrderByDescending(e => e.Timestamp)
                .Take(take)
                .Select(e => new EventStreamItem
                {
                    Id = e.Id,
                    StreamId = e.StreamId,
                    EventType = e.EventTypeName,
                    Timestamp = e.Timestamp.DateTime,
                    Version = e.Version,
                    Data = e.Data
                })
                .ToListAsync();

            return events.ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving event stream for {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }

    /// <summary>
    /// Get aggregate snapshots for export simulation
    /// </summary>
    public async Task<AggregateExportData> GetAggregateSnapshots(DateTime fromDate, DateTime toDate)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            // Get customers modified in the date range
            var customers = await session.Query<Customer>()
                .Where(c => c.LastModified >= fromDate && c.LastModified <= toDate)
                .ToListAsync();

            // Get order summaries for the date range
            var orderSummaries = await session.Query<OrderSummary>()
                .Where(o => o.LastModified >= fromDate && o.LastModified <= toDate)
                .ToListAsync();

            // Get customer summaries
            var customerSummaries = await session.Query<CustomerSummary>()
                .Where(c => c.LastModified >= fromDate && c.LastModified <= toDate)
                .ToListAsync();

            return new AggregateExportData
            {
                FromDate = fromDate,
                ToDate = toDate,
                Customers = customers.ToList(),
                OrderSummaries = orderSummaries.ToList(),
                CustomerSummaries = customerSummaries.ToList()
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving aggregate snapshots for {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }

    /// <summary>
    /// Get revenue analytics
    /// </summary>
    public async Task<RevenueAnalytics> GetRevenueAnalytics(DateTime fromDate, DateTime toDate)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            // Get orders in date range
            var orders = await session.Query<OrderSummary>()
                .Where(o => o.PlacedAt >= fromDate && o.PlacedAt <= toDate)
                .ToListAsync();

            // Calculate metrics
            var totalRevenue = orders.Where(o => o.Status != "Cancelled").Sum(o => o.TotalAmount);
            var averageOrderValue = orders.Any() ? orders.Average(o => o.TotalAmount) : 0;
            
            // Revenue by day
            var dailyRevenue = orders
                .Where(o => o.Status != "Cancelled")
                .GroupBy(o => o.PlacedAt.Date)
                .Select(g => new DailyRevenue
                {
                    Date = g.Key,
                    Revenue = g.Sum(o => o.TotalAmount),
                    OrderCount = g.Count()
                })
                .OrderBy(d => d.Date)
                .ToList();

            // Revenue by status
            var revenueByStatus = orders
                .GroupBy(o => o.Status)
                .ToDictionary(g => g.Key, g => g.Sum(o => o.TotalAmount));

            return new RevenueAnalytics
            {
                FromDate = fromDate,
                ToDate = toDate,
                TotalRevenue = totalRevenue,
                TotalOrders = orders.Count,
                AverageOrderValue = averageOrderValue,
                DailyRevenue = dailyRevenue,
                RevenueByStatus = revenueByStatus
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating revenue analytics for {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }

    /// <summary>
    /// Get customer behavior analytics
    /// </summary>
    public async Task<CustomerBehaviorAnalytics> GetCustomerBehaviorAnalytics(DateTime fromDate, DateTime toDate)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            // Get customer activity events
            var sessionEvents = await session.Events.QueryAllRawEvents()
                .Where(e => e.Timestamp >= fromDate && e.Timestamp <= toDate)
                .Where(e => e.EventTypeName == nameof(UserSessionStarted) || 
                           e.EventTypeName == nameof(ProductViewed) ||
                           e.EventTypeName == nameof(CartItemAdded))
                .ToListAsync();

            // Analyze session patterns
            var sessionStarts = sessionEvents.Where(e => e.EventTypeName == nameof(UserSessionStarted)).Count();
            var productViews = sessionEvents.Where(e => e.EventTypeName == nameof(ProductViewed)).Count();
            var cartAdditions = sessionEvents.Where(e => e.EventTypeName == nameof(CartItemAdded)).Count();

            // Get conversion data
            var customers = await session.Query<Customer>()
                .Where(c => c.RegisteredAt >= fromDate && c.RegisteredAt <= toDate)
                .ToListAsync();

            var newCustomerOrders = await session.Query<OrderSummary>()
                .Where(o => customers.Select(c => c.Id).Contains(o.CustomerId))
                .Where(o => o.PlacedAt >= fromDate && o.PlacedAt <= toDate)
                .CountAsync();

            var conversionRate = customers.Any() ? (double)newCustomerOrders / customers.Count * 100 : 0;

            return new CustomerBehaviorAnalytics
            {
                FromDate = fromDate,
                ToDate = toDate,
                TotalSessions = sessionStarts,
                TotalProductViews = productViews,
                TotalCartAdditions = cartAdditions,
                NewCustomers = customers.Count,
                NewCustomerOrders = newCustomerOrders,
                ConversionRate = conversionRate,
                AverageViewsPerSession = sessionStarts > 0 ? (double)productViews / sessionStarts : 0,
                CartAdditionRate = productViews > 0 ? (double)cartAdditions / productViews * 100 : 0
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating customer behavior analytics for {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }

    /// <summary>
    /// Get export readiness check - simulate what would be exported
    /// </summary>
    public async Task<ExportReadinessCheck> CheckExportReadiness(DateTime fromDate, DateTime toDate)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            var eventCount = await session.Events.QueryAllRawEvents()
                .Where(e => e.Timestamp >= fromDate && e.Timestamp <= toDate)
                .CountAsync();

            var aggregateCount = await session.Query<Customer>()
                .Where(c => c.LastModified >= fromDate && c.LastModified <= toDate)
                .CountAsync() +
                await session.Query<OrderSummary>()
                .Where(o => o.LastModified >= fromDate && o.LastModified <= toDate)
                .CountAsync();

            var timeSeriesCount = await session.Query<DailyOrderMetrics>()
                .Where(m => m.Date >= fromDate.Date && m.Date <= toDate.Date)
                .CountAsync();

            var estimatedFileSizeBytes = (eventCount * 500) + (aggregateCount * 1000) + (timeSeriesCount * 200);

            return new ExportReadinessCheck
            {
                FromDate = fromDate,
                ToDate = toDate,
                EventsToExport = eventCount,
                AggregatesToExport = aggregateCount,
                TimeSeriesToExport = timeSeriesCount,
                EstimatedFileSizeBytes = estimatedFileSizeBytes,
                EstimatedFileSizeMB = estimatedFileSizeBytes / (1024.0 * 1024.0),
                RecommendedBatchSize = Math.Max(1000, eventCount / 10),
                IsReady = eventCount > 0 || aggregateCount > 0 || timeSeriesCount > 0
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking export readiness for {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }
}

// Data Transfer Objects

public class EventStreamItem
{
    public Guid Id { get; set; }
    public Guid StreamId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
    public long Version { get; set; }
    public object? Data { get; set; }
}

public class AggregateExportData
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public List<Customer> Customers { get; set; } = new();
    public List<OrderSummary> OrderSummaries { get; set; } = new();
    public List<CustomerSummary> CustomerSummaries { get; set; } = new();
}

public class RevenueAnalytics
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public decimal TotalRevenue { get; set; }
    public int TotalOrders { get; set; }
    public decimal AverageOrderValue { get; set; }
    public List<DailyRevenue> DailyRevenue { get; set; } = new();
    public Dictionary<string, decimal> RevenueByStatus { get; set; } = new();
}

public class DailyRevenue
{
    public DateTime Date { get; set; }
    public decimal Revenue { get; set; }
    public int OrderCount { get; set; }
}

public class CustomerBehaviorAnalytics
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int TotalSessions { get; set; }
    public int TotalProductViews { get; set; }
    public int TotalCartAdditions { get; set; }
    public int NewCustomers { get; set; }
    public int NewCustomerOrders { get; set; }
    public double ConversionRate { get; set; }
    public double AverageViewsPerSession { get; set; }
    public double CartAdditionRate { get; set; }
}

public class ExportReadinessCheck
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int EventsToExport { get; set; }
    public int AggregatesToExport { get; set; }
    public int TimeSeriesToExport { get; set; }
    public long EstimatedFileSizeBytes { get; set; }
    public double EstimatedFileSizeMB { get; set; }
    public int RecommendedBatchSize { get; set; }
    public bool IsReady { get; set; }
}