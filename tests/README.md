# Critter.Analytics Testing Guide

Comprehensive testing guide for the Critter.Analytics library, covering unit tests, integration tests, and performance testing.

## 🧪 Test Overview

The test suite is organized into multiple layers:

- **Unit Tests**: Fast, isolated tests for core logic
- **Integration Tests**: Full-stack tests with real dependencies  
- **Performance Tests**: Load testing and benchmarking
- **Failure Scenario Tests**: Chaos engineering and error handling

## 📊 Test Statistics

Current test coverage:
- **Unit Tests**: 741 passing tests
- **Integration Tests**: Comprehensive end-to-end scenarios
- **Performance Tests**: Load testing with BenchmarkDotNet
- **Failure Tests**: Chaos engineering scenarios

## 🏃‍♂️ Running Tests

### Prerequisites

- .NET 9.0 SDK
- Docker (for integration tests)
- PostgreSQL (running locally or via Docker)

### Quick Test Run

```bash
# Run all unit tests
dotnet test tests/Critter.Analytics.UnitTests

# Run specific test categories
dotnet test tests/Critter.Analytics.UnitTests --filter Category=Models
dotnet test tests/Critter.Analytics.UnitTests --filter Category=Buffering
dotnet test tests/Critter.Analytics.UnitTests --filter Category=Monitoring

# Run with verbose output
dotnet test tests/Critter.Analytics.UnitTests --logger "console;verbosity=detailed"
```

### Integration Tests

Integration tests require external dependencies:

```bash
# Start test infrastructure
docker-compose -f tests/docker-compose.test.yml up -d

# Wait for services to be ready
sleep 30

# Run integration tests
dotnet test tests/Critter.Analytics.IntegrationTests

# Clean up
docker-compose -f tests/docker-compose.test.yml down -v
```

### Performance Tests

Performance tests use BenchmarkDotNet:

```bash
# Run performance benchmarks
dotnet run --project tests/Critter.Analytics.IntegrationTests \
  --configuration Release \
  --framework net9.0 \
  -- --filter *PerformanceTests*

# Run specific benchmark
dotnet run --project tests/Critter.Analytics.IntegrationTests \
  --configuration Release \
  -- --filter *BufferPerformanceTests*
```

## 📁 Test Project Structure

```
tests/
├── Critter.Analytics.UnitTests/
│   ├── Models/                    # Domain model tests
│   ├── Buffering/                # Buffer implementation tests
│   ├── Storage/                  # Storage provider tests
│   ├── Monitoring/               # Health check and metrics tests
│   ├── Marten/                   # Marten integration tests
│   ├── Wolverine/                # Wolverine integration tests
│   └── Mocks/                    # Mock implementations
├── Critter.Analytics.IntegrationTests/
│   ├── EndToEndExportTests.cs    # Complete workflow tests
│   ├── PerformanceTests.cs       # Load and stress tests
│   ├── FailureScenarioTests.cs   # Chaos engineering tests
│   ├── StorageIntegrationTests.cs # Storage provider tests
│   └── Writers/                  # Parquet writer integration
└── docker-compose.test.yml       # Test infrastructure
```

## 🔬 Unit Tests

### Test Categories

Unit tests are organized by functionality:

#### Model Tests (`tests/Critter.Analytics.UnitTests/Models/`)
- **ExportCheckpointTests**: Export state tracking
- **BufferedEventTests**: Event buffering logic
- **ExportResultTests**: Export result aggregation
- **ComponentExportResultTests**: Individual export results

```bash
# Run model tests only
dotnet test tests/Critter.Analytics.UnitTests --filter Category=Models
```

#### Buffering Tests (`tests/Critter.Analytics.UnitTests/Buffering/`)
- **ChannelEventBufferTests**: Channel-based buffering
- **CircularBufferTests**: Circular buffer implementation
- **BufferMetricsTests**: Buffer performance metrics
- **BufferStressTests**: High-load buffer testing (some skipped due to flakiness)

```bash
# Run buffering tests only
dotnet test tests/Critter.Analytics.UnitTests --filter Category=Buffering
```

#### Storage Tests (`tests/Critter.Analytics.UnitTests/Storage/`)
- **FileSystemStorageProviderTests**: Local file system storage
- **BasicParquetWriterTests**: Parquet file writing
- **BufferMetricsTests**: Storage metrics

```bash
# Run storage tests only
dotnet test tests/Critter.Analytics.UnitTests --filter Category=Storage
```

#### Integration Tests (`tests/Critter.Analytics.UnitTests/Marten/` and `Wolverine/`)
- **AnalyticsEventInterceptorTests**: Event interception (8 tests skipped due to Marten 8.6.0 API changes)
- **AnalyticsHealthCheckTests**: Health monitoring
- Various Wolverine integration tests

### Running Specific Test Classes

```bash
# Run specific test class
dotnet test tests/Critter.Analytics.UnitTests \
  --filter ClassName=Critter.Analytics.UnitTests.Models.ExportCheckpointTests

# Run specific test method
dotnet test tests/Critter.Analytics.UnitTests \
  --filter FullyQualifiedName~BufferedEventTests.Constructor_WithValidData_SetsProperties

# Run tests matching pattern
dotnet test tests/Critter.Analytics.UnitTests \
  --filter Name~Buffer
```

### Test Data and Mocks

The test suite includes comprehensive mock implementations:

```csharp
// Mock event buffer for testing
public class MockEventBuffer : IEventBuffer
{
    public List<BufferedEvent> Events { get; } = new();
    public bool TryAdd(BufferedEvent @event) => Events.Add(@event) || true;
    // ... more mock implementation
}

// Mock storage provider
public class MockStorageProvider : IStorageProvider  
{
    public Dictionary<string, byte[]> Files { get; } = new();
    public Task WriteAsync(Stream data, string path) => /* mock implementation */;
    // ... more mock implementation
}
```

## 🔗 Integration Tests

Integration tests validate complete workflows with real dependencies.

### Test Infrastructure

Integration tests use TestContainers for isolated testing:

```csharp
[Collection("Database")]
public class EndToEndExportTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres;
    private readonly IDocumentStore _documentStore;
    
    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        // Set up real Marten document store
    }
}
```

### Test Scenarios

#### End-to-End Export Tests (`EndToEndExportTests.cs`)

Tests complete export workflows:

```bash
# Run end-to-end tests
dotnet test tests/Critter.Analytics.IntegrationTests \
  --filter ClassName=EndToEndExportTests
```

**Test scenarios:**
- Full export with multiple data types
- Incremental export with checkpoints
- Real-time export with event interception
- Export result validation
- Storage verification

#### Performance Tests (`PerformanceTests.cs`)

Load testing and benchmarking:

```bash
# Run performance tests
dotnet test tests/Critter.Analytics.IntegrationTests \
  --filter ClassName=PerformanceTests
```

**Benchmark scenarios:**
- High-volume event processing
- Concurrent export operations
- Buffer performance under load
- Memory usage patterns
- Export throughput measurement

#### Failure Scenario Tests (`FailureScenarioTests.cs`)

Chaos engineering and error handling:

```bash
# Run failure scenario tests  
dotnet test tests/Critter.Analytics.IntegrationTests \
  --filter ClassName=FailureScenarioTests
```

**Failure scenarios:**
- Database connection failures
- Storage provider errors
- Network interruptions
- Memory pressure
- Concurrent access conflicts

#### Storage Integration Tests (`StorageIntegrationTests.cs`)

Tests all storage providers:

```bash
# Run storage integration tests
dotnet test tests/Critter.Analytics.IntegrationTests \
  --filter ClassName=StorageIntegrationTests
```

**Storage scenarios:**
- FileSystem provider with real files
- S3 provider with LocalStack
- Azure Blob Storage with Azurite
- Google Cloud Storage with fake-gcs-server
- Concurrent storage operations

### Integration Test Configuration

```json
{
  "ConnectionStrings": {
    "TestDatabase": "Host=localhost;Port=5433;Database=analytics_test;Username=test;Password=test"
  },
  "Analytics": {
    "Storage": {
      "Provider": "FileSystem",
      "FileSystem": {
        "BasePath": "./test-exports"
      }
    },
    "RealTimeExport": {
      "BufferSize": 1000,
      "BatchSize": 100,
      "FlushInterval": "00:00:05"
    }
  }
}
```

## ⚡ Performance Testing

### BenchmarkDotNet Integration

Performance tests use BenchmarkDotNet for accurate measurements:

```csharp
[MemoryDiagnoser]
[SimpleJob(RuntimeMoniker.Net90)]
public class BufferPerformanceBenchmarks
{
    [Benchmark]
    [Arguments(1000)]
    [Arguments(10000)]
    [Arguments(100000)]
    public void ChannelBuffer_Add_Events(int eventCount)
    {
        // Benchmark implementation
    }
}
```

### Running Benchmarks

```bash
# Run all benchmarks
dotnet run --project tests/Critter.Analytics.IntegrationTests \
  --configuration Release \
  -- --filter *Benchmark*

# Run specific benchmark class
dotnet run --project tests/Critter.Analytics.IntegrationTests \
  --configuration Release \
  -- --filter BufferPerformanceBenchmarks

# Export results to file
dotnet run --project tests/Critter.Analytics.IntegrationTests \
  --configuration Release \
  -- --filter *Benchmark* --exporters json,html
```

### Performance Metrics

Benchmarks measure:
- **Throughput**: Events processed per second
- **Memory Usage**: Allocation patterns and GC pressure
- **Latency**: p50, p95, p99 response times  
- **Concurrency**: Performance under concurrent load

## 🚨 Failure Testing

### Chaos Engineering Approach

Failure tests simulate real-world failure conditions:

```csharp
[Fact]
public async Task Export_DatabaseFailure_HandlesGracefully()
{
    // Simulate database connection failure
    await _postgres.StopAsync();
    
    // Attempt export operation
    var result = await _exporter.ExportIncremental(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow, 0);
    
    // Verify graceful degradation
    Assert.False(result.Success);
    Assert.Contains("database", result.ErrorMessage.ToLower());
}
```

### Failure Scenarios

- **Network Failures**: Simulated connection timeouts
- **Storage Failures**: Disk full, permission denied
- **Memory Pressure**: Out of memory conditions  
- **Concurrent Access**: Race conditions and deadlocks
- **Data Corruption**: Invalid data handling

## 📋 Test Data Management

### Test Data Generation

Tests use realistic data generators:

```csharp
public class TestDataBuilder
{
    public static List<BufferedEvent> CreateEvents(int count)
    {
        var faker = new Faker<BufferedEvent>()
            .RuleFor(e => e.Event, f => new TestEvent { Id = f.Random.Guid() })
            .RuleFor(e => e.StreamId, f => f.Random.Guid())
            .RuleFor(e => e.Timestamp, f => f.Date.Recent());
            
        return faker.Generate(count);
    }
}
```

### Data Cleanup

Tests ensure proper cleanup:

```csharp
public async Task DisposeAsync()
{
    // Clean up test data
    await _documentStore.Advanced.Clean.DeleteAllDocumentsAsync();
    
    // Stop test containers
    await _postgres.StopAsync();
    
    // Clean up test files
    if (Directory.Exists(_testPath))
        Directory.Delete(_testPath, recursive: true);
}
```

## 🔍 Test Debugging

### Debug Test Failures

```bash
# Run tests with detailed output
dotnet test tests/Critter.Analytics.UnitTests \
  --logger "console;verbosity=diagnostic" \
  --collect "Code Coverage"

# Debug specific failing test
dotnet test tests/Critter.Analytics.UnitTests \
  --filter "FullyQualifiedName~FailingTestName" \
  --logger "console;verbosity=diagnostic"
```

### Test Logging

Tests include structured logging:

```csharp
public class TestBase
{
    protected ILogger<T> CreateLogger<T>() =>
        LoggerFactory.Create(builder => 
            builder.AddConsole().SetMinimumLevel(LogLevel.Debug))
        .CreateLogger<T>();
}
```

### Visual Studio Integration

- Set breakpoints in test methods
- Use Test Explorer for visual test management
- Right-click tests to run/debug individually
- View test output in Output window

## 📊 Test Reporting

### Coverage Reports

Generate test coverage reports:

```bash
# Install coverage tools
dotnet tool install -g dotnet-reportgenerator-globaltool

# Run tests with coverage
dotnet test tests/Critter.Analytics.UnitTests \
  --collect:"XPlat Code Coverage" \
  --results-directory:./TestResults

# Generate HTML report
reportgenerator \
  "-reports:./TestResults/*/coverage.cobertura.xml" \
  "-targetdir:./TestResults/CoverageReport" \
  "-reporttypes:Html"

# Open report
open ./TestResults/CoverageReport/index.html
```

### Continuous Integration

GitHub Actions workflow example:

```yaml
name: Tests
on: [push, pull_request]

jobs:
  test:
    runs-on: ubuntu-latest
    services:
      postgres:
        image: postgres:15
        env:
          POSTGRES_PASSWORD: postgres
        options: >-
          --health-cmd pg_isready
          --health-interval 10s
          --health-timeout 5s
          --health-retries 5

    steps:
    - uses: actions/checkout@v3
    - uses: actions/setup-dotnet@v3
      with:
        dotnet-version: '9.0.x'
    
    - name: Run Unit Tests
      run: dotnet test tests/Critter.Analytics.UnitTests
    
    - name: Run Integration Tests  
      run: dotnet test tests/Critter.Analytics.IntegrationTests
```

## 🐛 Known Issues and Workarounds

### Skipped Tests

Some tests are currently skipped:

#### StreamAction Mocking Issues (8 tests skipped)
```csharp
[Fact(Skip = "StreamAction.Events property is not virtual in Marten 8.6.0 - cannot be mocked")]
public void Test_That_Is_Skipped() { }
```

**Workaround**: Use integration tests with real Marten instances instead of mocks.

#### Flaky Stress Tests (3 tests skipped)
```csharp
[Fact(Skip = "Stress test is flaky in parallel execution - skipping for CI stability")]
public void Flaky_Stress_Test() { }
```

**Workaround**: Run stress tests individually or in isolated test runs.

### Platform-Specific Issues

#### Docker on Windows
- Use WSL2 backend for better performance
- Ensure Docker Desktop has enough memory allocated

#### macOS M1/M2 
- Some Docker images may need platform specification:
```yaml
services:
  postgres:
    image: postgres:15-alpine
    platform: linux/amd64  # Add for M1/M2 compatibility
```

## ✅ Test Quality Guidelines

### Writing Good Tests

1. **AAA Pattern**: Arrange, Act, Assert
2. **Descriptive Names**: Test names should describe the scenario
3. **Single Responsibility**: One test, one concern
4. **Deterministic**: Tests should produce consistent results
5. **Fast**: Unit tests should complete quickly
6. **Isolated**: Tests shouldn't depend on other tests

### Test Naming Convention

```csharp
[Fact]
public void MethodName_Scenario_ExpectedBehavior()
{
    // Arrange
    var input = new TestData();
    
    // Act  
    var result = SystemUnderTest.Method(input);
    
    // Assert
    Assert.True(result.Success);
}
```

### Mock Usage Guidelines

- Mock external dependencies only
- Prefer stubs over mocks when possible
- Verify behavior, not implementation
- Keep mocks simple and focused

## 🚀 Continuous Testing

### Local Development Workflow

```bash
# Watch for changes and run tests automatically
dotnet watch test tests/Critter.Analytics.UnitTests

# Run tests on every save
find tests/ -name "*.cs" | entr -c dotnet test tests/Critter.Analytics.UnitTests
```

### Test-Driven Development

1. Write failing test first
2. Implement minimal code to pass
3. Refactor while keeping tests green
4. Repeat cycle

This comprehensive testing approach ensures the Critter.Analytics library is robust, performant, and reliable in production environments.