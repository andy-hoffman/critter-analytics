using Microsoft.AspNetCore.Mvc;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Configuration;
using Wolverine;
using SampleApp.Services;
using SampleApp.Domain;

namespace SampleApp.Controllers;

/// <summary>
/// API controller for manual export operations and analytics demonstrations
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class ExportController : ControllerBase
{
    private readonly IMessageBus _messageBus;
    private readonly IExportStateTracker _stateTracker;
    private readonly IEventStreamExporter _eventExporter;
    private readonly IAggregateExporter _aggregateExporter;
    private readonly ITimeSeriesExporter _timeSeriesExporter;
    private readonly AnalyticsOptions _analyticsOptions;
    private readonly AnalyticsQueryService _queryService;
    private readonly ILogger<ExportController> _logger;

    public ExportController(
        IMessageBus messageBus,
        IExportStateTracker stateTracker,
        IEventStreamExporter eventExporter,
        IAggregateExporter aggregateExporter,
        ITimeSeriesExporter timeSeriesExporter,
        AnalyticsOptions analyticsOptions,
        AnalyticsQueryService queryService,
        ILogger<ExportController> logger)
    {
        _messageBus = messageBus;
        _stateTracker = stateTracker;
        _eventExporter = eventExporter;
        _aggregateExporter = aggregateExporter;
        _timeSeriesExporter = timeSeriesExporter;
        _analyticsOptions = analyticsOptions;
        _queryService = queryService;
        _logger = logger;
    }

    /// <summary>
    /// Trigger a manual incremental export
    /// </summary>
    /// <param name="request">Export configuration</param>
    /// <returns>Export result</returns>
    [HttpPost("incremental")]
    [ProducesResponseType(typeof(ExportResult), 200)]
    [ProducesResponseType(400)]
    public async Task<ActionResult<ExportResult>> TriggerIncrementalExport([FromBody] ManualExportRequest request)
    {
        try
        {
            _logger.LogInformation("Manual incremental export triggered for date range {FromDate} to {ToDate}", 
                request.FromDate, request.ToDate);

            var checkpoint = await _stateTracker.GetLastCheckpoint("manual-incremental");
            
            var fromSequence = checkpoint?.EventSequence ?? 0;
            var tasks = new List<Task<ComponentExportResult>>();

            // Export events if requested
            if (request.IncludeEvents)
            {
                tasks.Add(_eventExporter.ExportIncremental(request.FromDate, request.ToDate, fromSequence));
            }

            // Export aggregates if requested
            if (request.IncludeAggregates)
            {
                tasks.Add(_aggregateExporter.ExportChanged<Order>(request.FromDate, request.ToDate));
            }

            // Export time series if requested
            if (request.IncludeTimeSeries)
            {
                tasks.Add(_timeSeriesExporter.ExportMetrics<DailyOrderMetrics>(request.FromDate, request.ToDate));
            }

            if (tasks.Any())
            {
                var taskResults = await Task.WhenAll(tasks);
                var result = ExportResult.CreateSuccess(taskResults);

                // Save checkpoint if successful
                if (result.Success)
                {
                    await _stateTracker.SaveCheckpoint(new ExportCheckpoint
                    {
                        ScheduleName = "manual-incremental",
                        Timestamp = request.ToDate,
                        EventSequence = taskResults.FirstOrDefault(r => r.Type == "EventStreams")?.LastSequence ?? fromSequence,
                        RecordCounts = taskResults.ToDictionary(r => r.Type, r => r.RecordCount)
                    });
                }
                
                return Ok(result);
            }
            else
            {
                return BadRequest(new { Error = "No export types selected" });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during manual incremental export");
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>
    /// Trigger a manual full export
    /// </summary>
    /// <param name="request">Export configuration</param>
    /// <returns>Export result</returns>
    [HttpPost("full")]
    [ProducesResponseType(typeof(ExportResult), 200)]
    [ProducesResponseType(400)]
    public async Task<ActionResult<ExportResult>> TriggerFullExport([FromBody] ManualExportRequest request)
    {
        try
        {
            _logger.LogInformation("Manual full export triggered for date range {FromDate} to {ToDate}", 
                request.FromDate, request.ToDate);

            var tasks = new List<Task<ComponentExportResult>>();

            // Export events if requested
            if (request.IncludeEvents)
            {
                tasks.Add(_eventExporter.ExportFull(request.FromDate, request.ToDate));
            }

            // Export aggregates if requested
            if (request.IncludeAggregates)
            {
                tasks.Add(_aggregateExporter.ExportSnapshots<Order>());
            }

            // Export time series if requested
            if (request.IncludeTimeSeries)
            {
                tasks.Add(_timeSeriesExporter.ExportMetrics<DailyOrderMetrics>(request.FromDate, request.ToDate));
            }

            if (tasks.Any())
            {
                var taskResults = await Task.WhenAll(tasks);
                var result = ExportResult.CreateSuccess(taskResults);

                // Save checkpoint if successful
                if (result.Success)
                {
                    await _stateTracker.SaveCheckpoint(new ExportCheckpoint
                    {
                        ScheduleName = "manual-full",
                        Timestamp = request.ToDate,
                        EventSequence = taskResults.FirstOrDefault(r => r.Type == "EventStreams")?.LastSequence ?? 0,
                        RecordCounts = taskResults.ToDictionary(r => r.Type, r => r.RecordCount)
                    });
                }
                
                return Ok(result);
            }
            else
            {
                return BadRequest(new { Error = "No export types selected" });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during manual full export");
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>
    /// Trigger export using a predefined schedule
    /// </summary>
    /// <param name="scheduleName">Name of the schedule to execute</param>
    /// <returns>Acceptance confirmation</returns>
    [HttpPost("schedule/{scheduleName}")]
    [ProducesResponseType(202)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> TriggerScheduledExport(string scheduleName)
    {
        var schedule = _analyticsOptions.Schedules.FirstOrDefault(s => s.Name == scheduleName);
        if (schedule == null)
        {
            return NotFound($"Schedule '{scheduleName}' not found");
        }

        try
        {
            _logger.LogInformation("Manual trigger of scheduled export: {ScheduleName}", scheduleName);

            // Send appropriate message based on schedule type
            if (schedule.Type == ExportType.Incremental)
            {
                await _messageBus.SendAsync(new RunIncrementalExport 
                { 
                    ScheduleName = scheduleName,
                    TriggeredManually = true 
                });
            }
            else
            {
                await _messageBus.SendAsync(new RunFullExport 
                { 
                    ScheduleName = scheduleName,
                    TriggeredManually = true 
                });
            }

            return Accepted($"Export '{scheduleName}' has been queued for execution");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error triggering scheduled export {ScheduleName}", scheduleName);
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>
    /// Get export status and history
    /// </summary>
    /// <param name="scheduleName">Optional schedule name to filter by</param>
    /// <returns>Export status information</returns>
    [HttpGet("status")]
    [ProducesResponseType(typeof(ExportStatusResponse), 200)]
    public async Task<ActionResult<ExportStatusResponse>> GetExportStatus([FromQuery] string? scheduleName = null)
    {
        try
        {
            var response = new ExportStatusResponse
            {
                AvailableSchedules = _analyticsOptions.Schedules.Select(s => new ScheduleInfo
                {
                    Name = s.Name,
                    Type = s.Type.ToString(),
                    IntervalMinutes = s.Interval?.TotalMinutes,
                    DailyAt = s.DailyAt?.ToString("HH:mm"),
                    WeeklyOn = s.WeeklyOn?.ToString(),
                    IncludesEvents = s.IncludeEventStreams,
                    IncludesAggregates = s.IncludeAggregates,
                    IncludesTimeSeries = s.IncludeTimeSeries
                }).ToList()
            };

            if (!string.IsNullOrEmpty(scheduleName))
            {
                var checkpoints = await _stateTracker.GetHistory(scheduleName, 10);
                response.RecentExports = checkpoints.Select(c => new ExportHistoryItem
                {
                    ScheduleName = c.ScheduleName,
                    Timestamp = c.Timestamp.DateTime,
                    EventSequence = c.EventSequence,
                    RecordCounts = c.RecordCounts
                }).ToList();
            }
            else
            {
                // Get history for all schedules
                var allHistory = new List<ExportHistoryItem>();
                foreach (var schedule in _analyticsOptions.Schedules)
                {
                    var checkpoints = await _stateTracker.GetHistory(schedule.Name, 5);
                    allHistory.AddRange(checkpoints.Select(c => new ExportHistoryItem
                    {
                        ScheduleName = c.ScheduleName,
                        Timestamp = c.Timestamp.DateTime,
                        EventSequence = c.EventSequence,
                        RecordCounts = c.RecordCounts
                    }));
                }
                response.RecentExports = allHistory.OrderByDescending(h => h.Timestamp).Take(20).ToList();
            }

            return Ok(response);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving export status");
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>
    /// Get analytics configuration information
    /// </summary>
    /// <returns>Current analytics configuration</returns>
    [HttpGet("config")]
    [ProducesResponseType(typeof(AnalyticsConfigResponse), 200)]
    public ActionResult<AnalyticsConfigResponse> GetAnalyticsConfig()
    {
        var response = new AnalyticsConfigResponse
        {
            StorageProvider = _analyticsOptions.Storage.Provider.ToString(),
            RealTimeExportEnabled = _analyticsOptions.EnableRealTimeExport,
            SchedulingEnabled = true, // TODO: Add to options if needed
            BufferSize = _analyticsOptions.RealTimeExport?.BufferSize ?? 0,
            BatchSize = _analyticsOptions.RealTimeExport?.BatchSize ?? 0,
            FlushIntervalMinutes = _analyticsOptions.RealTimeExport?.FlushInterval.TotalMinutes ?? 0,
            IncludedAggregateTypes = _analyticsOptions.AggregateTypes?.Select(t => t.Name).ToList() ?? new List<string>(),
            IncludedTimeSeriesTypes = _analyticsOptions.TimeSeriesProjections?.Select(t => t.Name).ToList() ?? new List<string>(),
            EventFilterEnabled = _analyticsOptions.EventFilter != null,
            IncludedEventTypes = new List<string>() // TODO: Add event filter if needed
        };

        return Ok(response);
    }

    /// <summary>
    /// Get sample data statistics
    /// </summary>
    /// <returns>Statistics about the current sample data</returns>
    [HttpGet("stats")]
    [ProducesResponseType(typeof(DataStatsResponse), 200)]
    public async Task<ActionResult<DataStatsResponse>> GetDataStats()
    {
        try
        {
            var stats = await _queryService.GetDataStatistics();
            return Ok(stats);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving data statistics");
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>
    /// Test the analytics pipeline with a small export
    /// </summary>
    /// <returns>Test results</returns>
    [HttpPost("test")]
    [ProducesResponseType(typeof(TestResult), 200)]
    public async Task<ActionResult<TestResult>> TestAnalyticsPipeline()
    {
        try
        {
            _logger.LogInformation("Running analytics pipeline test");

            var testStart = DateTime.UtcNow;
            var testFromDate = DateTime.UtcNow.AddHours(-1);
            var testToDate = DateTime.UtcNow;

            // Test each component
            var eventResult = await _eventExporter.ExportIncremental(testFromDate, testToDate, 0);
            var aggregateResult = await _aggregateExporter.ExportChanged<Order>(testFromDate, testToDate);
            var timeSeriesResult = await _timeSeriesExporter.ExportMetrics<DailyOrderMetrics>(testFromDate, testToDate);

            var result = new TestResult
            {
                TestStarted = testStart,
                TestCompleted = DateTime.UtcNow,
                EventExportSuccess = eventResult.Success,
                EventRecordCount = eventResult.RecordCount,
                AggregateExportSuccess = aggregateResult.Success,
                AggregateRecordCount = aggregateResult.RecordCount,
                TimeSeriesExportSuccess = timeSeriesResult.Success,
                TimeSeriesRecordCount = timeSeriesResult.RecordCount,
                OverallSuccess = eventResult.Success && aggregateResult.Success && timeSeriesResult.Success,
                Messages = new List<string>
                {
                    $"Event export: {eventResult.RecordCount} records",
                    $"Aggregate export: {aggregateResult.RecordCount} records",
                    $"Time series export: {timeSeriesResult.RecordCount} records"
                }
            };

            if (!result.OverallSuccess)
            {
                if (!eventResult.Success) result.Messages.Add($"Event export failed: {eventResult.ErrorMessage}");
                if (!aggregateResult.Success) result.Messages.Add($"Aggregate export failed: {aggregateResult.ErrorMessage}");
                if (!timeSeriesResult.Success) result.Messages.Add($"Time series export failed: {timeSeriesResult.ErrorMessage}");
            }

            _logger.LogInformation("Analytics pipeline test completed. Success: {Success}, Duration: {Duration}ms",
                result.OverallSuccess, result.Duration.TotalMilliseconds);

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during analytics pipeline test");
            return BadRequest(new { Error = ex.Message });
        }
    }
}

// Data Transfer Objects

public class ManualExportRequest
{
    public DateTime FromDate { get; set; } = DateTime.UtcNow.AddDays(-1);
    public DateTime ToDate { get; set; } = DateTime.UtcNow;
    public bool IncludeEvents { get; set; } = true;
    public bool IncludeAggregates { get; set; } = true;
    public bool IncludeTimeSeries { get; set; } = true;
}

public class ExportStatusResponse
{
    public List<ScheduleInfo> AvailableSchedules { get; set; } = new();
    public List<ExportHistoryItem> RecentExports { get; set; } = new();
}

public class ScheduleInfo
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public double? IntervalMinutes { get; set; }
    public string? DailyAt { get; set; }
    public string? WeeklyOn { get; set; }
    public bool IncludesEvents { get; set; }
    public bool IncludesAggregates { get; set; }
    public bool IncludesTimeSeries { get; set; }
}

public class ExportHistoryItem
{
    public string ScheduleName { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
    public long EventSequence { get; set; }
    public Dictionary<string, long> RecordCounts { get; set; } = new();
}

public class AnalyticsConfigResponse
{
    public string StorageProvider { get; set; } = string.Empty;
    public bool RealTimeExportEnabled { get; set; }
    public bool SchedulingEnabled { get; set; }
    public int BufferSize { get; set; }
    public int BatchSize { get; set; }
    public double FlushIntervalMinutes { get; set; }
    public List<string> IncludedAggregateTypes { get; set; } = new();
    public List<string> IncludedTimeSeriesTypes { get; set; } = new();
    public bool EventFilterEnabled { get; set; }
    public List<string> IncludedEventTypes { get; set; } = new();
}

public class DataStatsResponse
{
    public int TotalCustomers { get; set; }
    public int TotalOrders { get; set; }
    public int TotalEvents { get; set; }
    public decimal TotalRevenue { get; set; }
    public DateTime? OldestEventDate { get; set; }
    public DateTime? NewestEventDate { get; set; }
    public Dictionary<string, int> EventCountsByType { get; set; } = new();
    public Dictionary<string, int> AggregateCountsByType { get; set; } = new();
}

public class TestResult
{
    public DateTime TestStarted { get; set; }
    public DateTime TestCompleted { get; set; }
    public TimeSpan Duration => TestCompleted - TestStarted;
    
    public bool EventExportSuccess { get; set; }
    public long EventRecordCount { get; set; }
    
    public bool AggregateExportSuccess { get; set; }
    public long AggregateRecordCount { get; set; }
    
    public bool TimeSeriesExportSuccess { get; set; }
    public long TimeSeriesRecordCount { get; set; }
    
    public bool OverallSuccess { get; set; }
    public List<string> Messages { get; set; } = new();
}

// Wolverine message types (assuming these exist in the analytics library)
public class RunIncrementalExport
{
    public string ScheduleName { get; set; } = string.Empty;
    public bool TriggeredManually { get; set; }
}

public class RunFullExport
{
    public string ScheduleName { get; set; } = string.Empty;
    public bool TriggeredManually { get; set; }
}