# Troubleshooting Guide

## Table of Contents
- [Common Issues](#common-issues)
- [Performance Issues](#performance-issues)
- [Export Failures](#export-failures)
- [Buffer Issues](#buffer-issues)
- [Storage Problems](#storage-problems)
- [Kubernetes Issues](#kubernetes-issues)
- [Debugging Tools](#debugging-tools)
- [FAQ](#faq)

## Common Issues

### 1. Analytics Not Capturing Events

**Symptoms:**
- No events in buffer
- Export files are empty
- Metrics show 0 events processed

**Diagnosis:**
```csharp
// Check if analytics is enabled
var options = serviceProvider.GetService<IOptions<AnalyticsOptions>>();
Console.WriteLine($"Analytics enabled: {options.Value.EnableRealTimeExport}");

// Check buffer status
var buffer = serviceProvider.GetService<IEventBuffer>();
Console.WriteLine($"Buffer count: {buffer.Count}");
Console.WriteLine($"Buffer capacity: {buffer.Capacity}");
```

**Solutions:**

1. **Verify configuration:**
```csharp
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics.EnableRealTimeExport(); // ← Make sure this is called
});
```

2. **Check Wolverine integration:**
```csharp
opts.UseWolverineAnalytics(); // ← Required for side effects
```

3. **Verify Marten integration:**
```csharp
opts.UseWolverineAnalytics(); // ← Required for projections
```

4. **Check logs for errors:**
```bash
kubectl logs -n analytics deployment/analytics-processor --tail=100 | grep ERROR
```

### 2. High Memory Usage

**Symptoms:**
- OOMKilled pods
- Slow processing
- Memory alerts firing

**Diagnosis:**
```bash
# Check memory usage
kubectl top pods -n analytics

# Check buffer metrics
curl http://analytics-processor/metrics | grep buffer_utilization
```

**Solutions:**

1. **Reduce buffer size:**
```csharp
analytics.WithRealTimeOptions(rt =>
{
    rt.BufferSize = 10_000; // Reduce from 50_000
    rt.BatchSize = 1_000;   // Reduce batch size
});
```

2. **Increase memory limits:**
```yaml
resources:
  limits:
    memory: 2Gi  # Increase from 1Gi
```

3. **Enable backpressure:**
```csharp
analytics.WithRealTimeOptions(rt =>
{
    rt.EnableBackpressure = true;
    rt.BackpressureThreshold = 0.8; // Start dropping at 80%
});
```

### 3. Exports Taking Too Long

**Symptoms:**
- Timeout errors
- Incomplete exports
- Jobs failing

**Diagnosis:**
```sql
-- Check event volume
SELECT COUNT(*), DATE_TRUNC('hour', timestamp) as hour
FROM mt_events
WHERE timestamp > NOW() - INTERVAL '24 hours'
GROUP BY hour
ORDER BY hour;
```

**Solutions:**

1. **Increase parallelism:**
```csharp
analytics.WithPerformance(perf =>
{
    perf.MaxParallelExports = 10;  // Increase from 5
    perf.QueryBatchSize = 50_000;  // Increase batch size
});
```

2. **Optimize queries:**
```csharp
// Add indexes
opts.Schema.For<YourAggregate>()
    .Index(x => x.LastModified)
    .Index(x => x.TenantId);
```

3. **Scale horizontally:**
```yaml
kubectl scale deployment analytics-processor --replicas=5 -n analytics
```

## Performance Issues

### Slow Event Processing

**Diagnosis Script:**
```bash
#!/bin/bash
# Check processing rate
EVENTS_BEFORE=$(curl -s http://analytics-processor/metrics | grep 'analytics_events_processed_total' | awk '{print $2}')
sleep 60
EVENTS_AFTER=$(curl -s http://analytics-processor/metrics | grep 'analytics_events_processed_total' | awk '{print $2}')
RATE=$((($EVENTS_AFTER - $EVENTS_BEFORE) / 60))
echo "Processing rate: $RATE events/second"
```

**Common Causes:**

1. **Database bottleneck:**
```sql
-- Check database load
SELECT 
    datname,
    numbackends,
    xact_commit,
    xact_rollback,
    blks_read,
    blks_hit,
    tup_returned,
    tup_fetched
FROM pg_stat_database
WHERE datname = 'marten';
```

2. **Network latency:**
```bash
# Test storage latency
time aws s3 cp test.txt s3://your-bucket/test.txt
```

3. **Insufficient resources:**
```bash
# Check CPU throttling
kubectl describe pod <pod-name> -n analytics | grep -A 5 "cpu"
```

### Memory Leaks

**Detection:**
```csharp
// Add memory monitoring
public class MemoryMonitor : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var gcInfo = GC.GetTotalMemory(false);
            var gen0 = GC.CollectionCount(0);
            var gen1 = GC.CollectionCount(1);
            var gen2 = GC.CollectionCount(2);
            
            _logger.LogInformation("Memory: {Memory}MB, GC: {Gen0}/{Gen1}/{Gen2}",
                gcInfo / 1024 / 1024, gen0, gen1, gen2);
            
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
```

**Solutions:**

1. **Force garbage collection:**
```csharp
// After large exports
GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
```

2. **Use memory pooling:**
```csharp
// Use ArrayPool for temporary buffers
var pool = ArrayPool<byte>.Shared;
var buffer = pool.Rent(bufferSize);
try
{
    // Use buffer
}
finally
{
    pool.Return(buffer, clearArray: true);
}
```

## Export Failures

### Partial Export Failures

**Error Message:**
```
Export failed: One or more components failed to export
```

**Diagnosis:**
```csharp
// Check component-specific failures
var result = await exporter.ExportIncremental(from, to, lastSequence);
foreach (var component in result.Results)
{
    if (!component.Success)
    {
        _logger.LogError("Component {Type} failed: {Error}", 
            component.Type, component.ErrorMessage);
    }
}
```

**Solutions:**

1. **Enable retry logic:**
```csharp
wolverineOptions.Policies.OnException<ExportException>()
    .RetryWithCooldown(1.Seconds(), 5.Seconds(), 30.Seconds());
```

2. **Implement circuit breaker:**
```csharp
analytics.WithCircuitBreaker(cb =>
{
    cb.FailureThreshold = 3;
    cb.SuccessThreshold = 2;
    cb.Timeout = TimeSpan.FromMinutes(5);
});
```

### Storage Write Failures

**Error Messages:**
```
StorageException: Access Denied
StorageException: Timeout writing to S3
```

**Solutions:**

1. **Check IAM permissions:**
```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Action": [
        "s3:PutObject",
        "s3:GetObject",
        "s3:ListBucket"
      ],
      "Resource": [
        "arn:aws:s3:::analytics-bucket/*",
        "arn:aws:s3:::analytics-bucket"
      ]
    }
  ]
}
```

2. **Verify credentials:**
```bash
# Test AWS credentials
aws s3 ls s3://analytics-bucket/ --profile analytics

# In Kubernetes, check service account
kubectl describe sa analytics-processor -n analytics
```

3. **Check network policies:**
```yaml
# Allow egress to S3
apiVersion: networking.k8s.io/v1
kind: NetworkPolicy
metadata:
  name: allow-s3-egress
spec:
  podSelector:
    matchLabels:
      app: analytics-processor
  policyTypes:
  - Egress
  egress:
  - to:
    - ipBlock:
        cidr: 0.0.0.0/0
    ports:
    - protocol: TCP
      port: 443
```

## Buffer Issues

### Buffer Constantly Full

**Symptoms:**
- High drop rate
- `buffer_full` errors
- Poor performance

**Diagnosis:**
```csharp
// Monitor buffer metrics
var metrics = buffer.Metrics;
Console.WriteLine($"Drop rate: {metrics.DropRate}%");
Console.WriteLine($"Peak size: {metrics.PeakSize}");
Console.WriteLine($"Average wait time: {metrics.AverageWaitTime}ms");
```

**Solutions:**

1. **Increase buffer size:**
```csharp
analytics.WithRealTimeOptions(rt =>
{
    rt.BufferSize = 100_000; // Increase significantly
});
```

2. **Process more frequently:**
```csharp
analytics.WithRealTimeOptions(rt =>
{
    rt.FlushInterval = TimeSpan.FromSeconds(10); // Reduce from 60s
    rt.BatchSize = 500; // Smaller batches, more frequent
});
```

3. **Add more workers:**
```yaml
kubectl scale deployment analytics-processor --replicas=10 -n analytics
```

### Events Being Dropped

**Monitoring:**
```prometheus
# Prometheus query for drop rate
rate(analytics_buffer_dropped_total[5m]) / 
(rate(analytics_buffer_added_total[5m]) + rate(analytics_buffer_dropped_total[5m])) * 100
```

**Solutions:**

1. **Change buffer strategy:**
```csharp
// Instead of dropping newest, drop oldest
analytics.WithBufferStrategy(BufferFullStrategy.DropOldest);
```

2. **Implement overflow handling:**
```csharp
public class OverflowHandler
{
    public async Task HandleOverflow(IEnumerable<BufferedEvent> droppedEvents)
    {
        // Write to secondary storage
        await _secondaryStorage.WriteAsync(droppedEvents);
        
        // Alert operations team
        await _alertService.SendAlert("Buffer overflow", droppedEvents.Count());
    }
}
```

## Storage Problems

### S3 Throttling

**Error:**
```
AmazonS3Exception: Please reduce your request rate
```

**Solutions:**

1. **Implement exponential backoff:**
```csharp
var retryPolicy = Policy
    .Handle<AmazonS3Exception>(ex => ex.StatusCode == HttpStatusCode.ServiceUnavailable)
    .WaitAndRetryAsync(
        3,
        retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)),
        onRetry: (outcome, timespan, retryCount, context) =>
        {
            _logger.LogWarning("S3 retry {Count} after {Delay}ms", retryCount, timespan.TotalMilliseconds);
        });
```

2. **Use S3 Transfer Acceleration:**
```csharp
var s3Config = new AmazonS3Config
{
    UseAccelerateEndpoint = true,
    RegionEndpoint = RegionEndpoint.USEast1
};
```

3. **Implement request batching:**
```csharp
// Batch multiple small files into larger ones
public async Task WritePartitionBatchAsync(IEnumerable<Partition> partitions)
{
    var tasks = partitions
        .Batch(10) // Process 10 at a time
        .Select(batch => WritePartitionsAsync(batch));
    
    await Task.WhenAll(tasks);
}
```

## Kubernetes Issues

### Pod Crashes

**Diagnosis:**
```bash
# Check pod events
kubectl describe pod <pod-name> -n analytics

# Check previous logs
kubectl logs <pod-name> -n analytics --previous

# Check resource usage
kubectl top pod <pod-name> -n analytics
```

**Common Causes:**

1. **OOMKilled:**
```yaml
# Increase memory limits
resources:
  limits:
    memory: 4Gi
  requests:
    memory: 2Gi
```

2. **Liveness probe failing:**
```yaml
# Adjust probe settings
livenessProbe:
  httpGet:
    path: /health/live
    port: http
  initialDelaySeconds: 60  # Increase startup time
  periodSeconds: 30
  timeoutSeconds: 10       # Increase timeout
  failureThreshold: 5      # Allow more failures
```

3. **Startup issues:**
```yaml
# Add startup probe
startupProbe:
  httpGet:
    path: /health/startup
    port: http
  periodSeconds: 10
  failureThreshold: 30  # Allow 5 minutes to start
```

### CronJob Not Running

**Diagnosis:**
```bash
# Check CronJob status
kubectl get cronjobs -n analytics

# Check job history
kubectl get jobs -n analytics

# Check for suspended jobs
kubectl get cronjobs -n analytics -o json | jq '.items[] | select(.spec.suspend==true)'
```

**Solutions:**

1. **Check schedule syntax:**
```yaml
# Verify cron expression
spec:
  schedule: "0 2 * * *"  # Correct: Daily at 2 AM
  # schedule: "0 2 * * * *"  # Wrong: Too many fields
```

2. **Check concurrency policy:**
```yaml
spec:
  concurrencyPolicy: Allow  # Change from Forbid if jobs overlap
```

3. **Check time zone:**
```yaml
# Set explicit timezone
spec:
  timeZone: "America/New_York"
  schedule: "0 2 * * *"
```

## Debugging Tools

### Enable Debug Logging

```csharp
// appsettings.Development.json
{
  "Logging": {
    "LogLevel": {
      "Default": "Debug",
      "Critter.Analytics": "Trace",
      "Wolverine": "Debug",
      "Marten": "Debug"
    }
  }
}
```

### Database Queries

```sql
-- Check event processing lag
SELECT 
    MAX(seq_id) - MIN(seq_id) as total_events,
    MAX(timestamp) - MIN(timestamp) as time_range,
    COUNT(*) / EXTRACT(EPOCH FROM (MAX(timestamp) - MIN(timestamp))) as events_per_second
FROM mt_events
WHERE timestamp > NOW() - INTERVAL '1 hour';

-- Check export checkpoint status
SELECT 
    schedule_name,
    timestamp as last_export,
    event_sequence,
    NOW() - timestamp as time_since_export
FROM export_checkpoints
ORDER BY timestamp DESC;

-- Find large aggregates
SELECT 
    type,
    COUNT(*) as count,
    AVG(LENGTH(data::text)) as avg_size,
    MAX(LENGTH(data::text)) as max_size
FROM mt_doc_aggregate
GROUP BY type
ORDER BY count DESC;
```

### Metrics Queries

```prometheus
# Processing rate
rate(analytics_events_processed_total[5m])

# Error rate
rate(analytics_errors_total[5m]) / rate(analytics_events_processed_total[5m])

# P95 latency
histogram_quantile(0.95, rate(analytics_processing_duration_seconds_bucket[5m]))

# Buffer health
analytics_buffer_utilization_percent
```

### Health Check Script

```bash
#!/bin/bash
# health_check.sh

echo "🔍 Analytics Health Check"
echo "========================"

# Check pods
echo -e "\n📦 Pod Status:"
kubectl get pods -n analytics

# Check recent events
echo -e "\n📅 Recent Events:"
kubectl get events -n analytics --sort-by='.lastTimestamp' | head -10

# Check metrics
echo -e "\n📊 Current Metrics:"
curl -s http://analytics-processor/metrics | grep -E "analytics_.*_total|buffer_utilization"

# Check storage
echo -e "\n💾 Storage Check:"
aws s3 ls s3://analytics-bucket/exports/ --recursive --summarize | tail -5

# Check database
echo -e "\n🗄️ Database Status:"
kubectl exec -it deploy/analytics-processor -n analytics -- psql -c "SELECT COUNT(*) FROM mt_events WHERE timestamp > NOW() - INTERVAL '1 hour';"

echo -e "\n✅ Health check complete"
```

## FAQ

### Q: Why are events being dropped?

**A:** Events are dropped when:
1. Buffer is full (check `BufferSize` configuration)
2. Processing can't keep up (scale horizontally)
3. Circuit breaker is open (check error logs)

### Q: How to handle backpressure?

**A:** Implement these strategies:
1. Use `BoundedChannelFullMode.DropWrite`
2. Enable KEDA auto-scaling
3. Implement secondary overflow storage
4. Alert on high drop rates

### Q: Export files are too small/large?

**A:** Adjust partitioning:
```csharp
analytics.WithRealTimeOptions(rt =>
{
    rt.OptimalFileSize = 100 * 1024 * 1024; // 100MB
    rt.BatchSize = 10_000; // Larger batches
});
```

### Q: How to replay failed exports?

**A:** Use the CLI:
```bash
# Replay specific time range
dotnet analytics-cli incremental \
  --schedule replay \
  --from "2024-01-15T00:00:00Z" \
  --to "2024-01-15T23:59:59Z"
```

### Q: How to monitor costs?

**A:** Track these metrics:
- Storage: GB stored and requests
- Compute: CPU/memory usage
- Network: Egress bandwidth
- Database: Query volume

### Q: Can I use multiple storage providers?

**A:** Yes, implement custom storage provider:
```csharp
public class MultiStorageProvider : IStorageProvider
{
    private readonly IStorageProvider _primary;
    private readonly IStorageProvider _secondary;
    
    public async Task<string> WriteAsync(Stream data, string path)
    {
        // Write to both
        var task1 = _primary.WriteAsync(data, path);
        var task2 = _secondary.WriteAsync(data, path);
        await Task.WhenAll(task1, task2);
        return task1.Result;
    }
}
```

### Q: How to handle schema evolution?

**A:** Use versioned exports:
```csharp
public class VersionedExporter
{
    public async Task ExportAsync<T>(IEnumerable<T> data, int version)
    {
        var path = $"v{version}/{typeof(T).Name}/{DateTime.UtcNow:yyyy/MM/dd}/data.parquet";
        await _writer.WriteAsync(data, path);
    }
}
```

## Getting Help

### Support Channels

1. **GitHub Issues**: [github.com/yourorg/wolverine-marten-analytics/issues](https://github.com)
2. **Slack**: #analytics-support
3. **Documentation**: [docs/README.md](../README.md)

### Information to Provide

When reporting issues, include:
1. Version information
2. Configuration (sanitized)
3. Error messages and stack traces
4. Metrics/monitoring data
5. Steps to reproduce

### Emergency Procedures

**Complete failure:**
```bash
# 1. Stop processing
kubectl scale deployment analytics-processor --replicas=0 -n analytics

# 2. Clear buffer
kubectl exec -it deploy/analytics-processor -n analytics -- redis-cli FLUSHDB

# 3. Reset checkpoints
kubectl exec -it deploy/analytics-processor -n analytics -- psql -c "DELETE FROM export_checkpoints WHERE schedule_name = 'problematic';"

# 4. Restart with reduced load
kubectl scale deployment analytics-processor --replicas=1 -n analytics
```