# Critter.Analytics Sample Application

A comprehensive sample application demonstrating the Critter.Analytics library in action. This sample showcases event sourcing, CQRS patterns, and automated analytics exports with real-world business scenarios.

## 🎯 What This Sample Demonstrates

- **Event Sourcing**: Complete order and customer management with event streams
- **Analytics Export**: Automated export of events, aggregates, and time-series data
- **Real-time Processing**: Live event capture and micro-batching
- **Multiple Storage Providers**: File system, S3-compatible storage (MinIO)
- **Comprehensive API**: RESTful endpoints for all operations
- **Production Patterns**: Docker deployment, monitoring, observability

## 🚀 Quick Start

### Prerequisites

- Docker and Docker Compose
- .NET 9.0 SDK (for development)
- curl (for API testing)

### Option 1: Automated Setup (Recommended)

```bash
# Clone and navigate to samples directory
cd samples

# Run the setup script
./scripts/setup.sh
```

This will:
- Build the Docker containers
- Start all services (PostgreSQL, MinIO, Sample App)
- Configure storage buckets
- Display service URLs and credentials

### Option 2: Manual Setup

```bash
# 1. Copy environment file
cp .env.example .env

# 2. Build and start services
docker-compose build
docker-compose up -d

# 3. Wait for services to start (check health)
docker-compose ps

# 4. Set up MinIO bucket (if using S3 storage)
./scripts/setup-minio.sh
```

## 🌐 Service Access

Once running, access these services:

| Service | URL | Credentials |
|---------|-----|------------|
| **Sample App API** | http://localhost:8080 | - |
| **Swagger UI** | http://localhost:8080 | - |
| **PostgreSQL** | localhost:5432 | postgres / postgres |
| **MinIO Console** | http://localhost:9001 | minioadmin / minioadmin123 |
| **MinIO API** | http://localhost:9000 | minioadmin / minioadmin123 |

### Optional Monitoring Services

Start monitoring stack:
```bash
docker-compose --profile monitoring up -d
```

| Service | URL | Credentials |
|---------|-----|------------|
| **Prometheus** | http://localhost:9090 | - |
| **Grafana** | http://localhost:3000 | admin / admin123 |
| **Jaeger** | http://localhost:16686 | - |

## 📊 Using the Sample Application

### 1. Generate Sample Data

Create customers and orders to work with:

```bash
# Generate default dataset (100 customers, 500 orders)
curl -X POST "http://localhost:8080/api/data/generate" \
  -H "Content-Type: application/json" \
  -d '{
    "customerCount": 100,
    "orderCount": 500,
    "daysOfHistory": 30,
    "orderComplexity": "Medium",
    "includeUserActivity": true,
    "includePaymentEvents": true
  }'
```

### 2. Explore the API

Visit the Swagger UI at http://localhost:8080 to explore all endpoints:

- **Orders**: Create, ship, complete, cancel orders
- **Customers**: Register, update customer profiles  
- **Data Generation**: Generate realistic test data
- **Analytics Exports**: Manual export triggers
- **Query Analytics**: Retrieve analytics insights

### 3. Trigger Analytics Exports

#### Manual Incremental Export
```bash
curl -X POST "http://localhost:8080/api/export/incremental" \
  -H "Content-Type: application/json" \
  -d '{
    "fromDate": "2024-01-01T00:00:00Z",
    "toDate": "2024-12-31T23:59:59Z",
    "includeEvents": true,
    "includeAggregates": true,
    "includeTimeSeries": true
  }'
```

#### Manual Full Export
```bash
curl -X POST "http://localhost:8080/api/export/full" \
  -H "Content-Type: application/json" \
  -d '{
    "fromDate": "2024-01-01T00:00:00Z",
    "toDate": "2024-12-31T23:59:59Z",
    "includeEvents": true,
    "includeAggregates": true,
    "includeTimeSeries": true
  }'
```

#### Trigger Scheduled Export
```bash
# Trigger the hourly incremental export
curl -X POST "http://localhost:8080/api/export/schedule/hourly-incremental"

# Trigger the daily full export
curl -X POST "http://localhost:8080/api/export/schedule/daily-full"
```

### 4. View Export Results

Check export files in storage:

**File System Storage:**
```bash
# View exported files
ls -la analytics-exports/

# View file contents (Parquet files require special tools)
docker exec analytics-sampleapp ls -la /app/analytics-exports/
```

**MinIO S3 Storage:**
1. Open MinIO Console: http://localhost:9001
2. Login: minioadmin / minioadmin123
3. Browse the `analytics-exports` bucket

### 5. Monitor Analytics Pipeline

#### Check Export Status
```bash
curl "http://localhost:8080/api/export/status"
```

#### View Data Statistics
```bash
curl "http://localhost:8080/api/export/stats"
```

#### Test Pipeline Health
```bash
curl -X POST "http://localhost:8080/api/export/test"
```

#### View System Health
```bash
curl "http://localhost:8080/health"
```

## 🏗️ Application Architecture

### Domain Model

The sample application models an e-commerce system:

```
Customer Aggregate:
├── CustomerRegistered
├── CustomerProfileUpdated
└── Customer Document

Order Aggregate:
├── OrderPlaced
├── OrderShipped  
├── OrderCompleted
├── OrderCancelled
└── Order Document

Analytics Events:
├── UserSessionStarted
├── ProductViewed
├── CartItemAdded
├── PaymentProcessed
└── PaymentFailed
```

### Analytics Configuration

The application demonstrates multiple export strategies:

```csharp
// Real-time export (continuous micro-batching)
analytics.EnableRealTimeExport = true;
analytics.RealTimeExport = new RealTimeExportOptions
{
    BufferSize = 10000,
    BatchSize = 1000,
    FlushInterval = TimeSpan.FromMinutes(5)
};

// Scheduled exports
analytics.AddSchedule("hourly-incremental", schedule => schedule
    .AsIncremental()
    .Every(TimeSpan.FromHours(1))
    .IncludeEventStreams()
    .IncludeAggregates());

analytics.AddSchedule("daily-full", schedule => schedule
    .AsFull()
    .At(new TimeOnly(2, 0))
    .IncludeAll());
```

### Storage Providers

Configure different storage backends via environment variables:

```bash
# File System (default)
Analytics__StorageProvider=FileSystem
Analytics__FileSystem__BasePath=./analytics-exports

# S3 Compatible (MinIO)
Analytics__StorageProvider=S3
Analytics__S3__BucketName=analytics-exports
Analytics__S3__ServiceURL=http://minio:9000
Analytics__S3__AccessKey=minioadmin
Analytics__S3__SecretKey=minioadmin123
```

## 🔧 Development

### Running Locally (Development Mode)

```bash
# Start only the infrastructure (PostgreSQL + MinIO)
docker-compose up -d postgres minio

# Run the application locally
cd SampleApp
dotnet run

# Or with specific configuration
ASPNETCORE_ENVIRONMENT=Development \
ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=sampleapp;Username=postgres;Password=postgres" \
dotnet run
```

### Project Structure

```
SampleApp/
├── Controllers/           # API Controllers
│   └── ExportController.cs    # Analytics export endpoints
├── Domain/               # Domain models and events
│   ├── OrderAggregate.cs      # Order business logic
│   ├── OrderEvents.cs         # Domain events
│   └── Projections.cs         # Read model projections
├── Services/             # Business services
│   ├── SampleDataGenerator.cs # Test data generation
│   ├── OrderService.cs        # Order operations
│   ├── CustomerService.cs     # Customer operations
│   └── AnalyticsQueryService.cs # Analytics queries
├── Program.cs            # Application startup
├── Dockerfile           # Container definition
└── appsettings.json     # Configuration
```

### Configuration Options

See `.env.example` for all configuration options:

- **Database**: PostgreSQL connection settings
- **Analytics**: Storage providers, export schedules, performance tuning
- **Logging**: Structured logging with Serilog
- **Monitoring**: OpenTelemetry, Prometheus metrics
- **Security**: Authentication, authorization (extensible)

## 🧪 Testing the Integration

### Basic Workflow Test

1. **Generate Data**: Create customers and orders
2. **Wait for Real-time**: Real-time exports happen automatically
3. **Manual Export**: Trigger incremental export
4. **Verify Files**: Check storage for Parquet files
5. **Query Results**: Use analytics endpoints to query data

### Automated Testing Script

```bash
#!/bin/bash
# comprehensive-test.sh

echo "🧪 Running comprehensive analytics test..."

# 1. Generate sample data
echo "1. Generating sample data..."
curl -X POST "http://localhost:8080/api/data/generate" \
  -H "Content-Type: application/json" \
  -d '{"customerCount": 50, "orderCount": 200}'

# 2. Wait for data to be processed
echo "2. Waiting for data processing..."
sleep 10

# 3. Test analytics pipeline
echo "3. Testing analytics pipeline..."
curl -X POST "http://localhost:8080/api/export/test"

# 4. Trigger incremental export
echo "4. Running incremental export..."
curl -X POST "http://localhost:8080/api/export/incremental" \
  -H "Content-Type: application/json" \
  -d '{
    "fromDate": "2024-01-01T00:00:00Z",
    "toDate": "2024-12-31T23:59:59Z",
    "includeEvents": true,
    "includeAggregates": true,
    "includeTimeSeries": true
  }'

# 5. Check export status
echo "5. Checking export status..."
curl "http://localhost:8080/api/export/status"

# 6. View data statistics  
echo "6. Viewing data statistics..."
curl "http://localhost:8080/api/export/stats"

echo "✅ Comprehensive test completed!"
```

Make it executable and run:
```bash
chmod +x comprehensive-test.sh
./comprehensive-test.sh
```

## 📈 Monitoring and Observability

### Application Metrics

The sample exposes metrics for:
- Export operation counts and durations
- Buffer utilization
- Error rates
- Event processing throughput

Access metrics:
```bash
curl http://localhost:8080/metrics
```

### Structured Logging

All operations are logged with structured data:
```json
{
  "timestamp": "2024-01-15T10:30:00.123Z",
  "level": "Information",
  "message": "Export completed successfully",
  "properties": {
    "ExportType": "Incremental",
    "RecordCount": 1234,
    "Duration": "00:02:15.456",
    "StorageProvider": "S3"
  }
}
```

### Health Checks

The application provides health endpoints:
```bash
curl http://localhost:8080/health
curl http://localhost:8080/health/ready
curl http://localhost:8080/health/live
```

## 🛠️ Troubleshooting

### Common Issues

#### Services Won't Start
```bash
# Check service status
docker-compose ps

# View service logs
docker-compose logs postgres
docker-compose logs minio
docker-compose logs sampleapp

# Restart specific service
docker-compose restart sampleapp
```

#### MinIO Connection Issues
```bash
# Check MinIO is accessible
curl http://localhost:9000/minio/health/live

# Verify bucket exists
docker exec -it analytics-minio mc ls local/

# Create bucket manually
docker exec -it analytics-minio mc mb local/analytics-exports
```

#### Database Connection Issues
```bash
# Test PostgreSQL connection
docker exec -it analytics-postgres psql -U postgres -d sampleapp -c "SELECT version();"

# Check database exists
docker exec -it analytics-postgres psql -U postgres -l
```

#### Export Files Not Created
1. Check storage provider configuration in logs
2. Verify storage permissions
3. Check export operation logs
4. Ensure data exists to export

### Performance Tuning

For better performance with larger datasets:

```bash
# Increase buffer sizes
Analytics__RealTimeExport__BufferSize=50000
Analytics__RealTimeExport__BatchSize=5000

# Optimize database
Analytics__Performance__QueryBatchSize=10000
Analytics__Performance__MaxParallelExports=5

# Tune PostgreSQL (in docker-compose.yml)
POSTGRES_INITDB_ARGS=--data-checksums
```

## 🔄 Cleanup

Stop and remove all services:
```bash
# Stop services
docker-compose down

# Remove volumes (WARNING: deletes all data)
docker-compose down -v

# Remove images
docker-compose down --rmi all

# Clean up analytics files
rm -rf analytics-exports/*
rm -rf logs/*
```

## 📚 Next Steps

After exploring this sample:

1. **Integrate with your application**: Use the patterns shown here
2. **Customize export schedules**: Modify schedules for your needs
3. **Add custom projections**: Create domain-specific read models
4. **Extend storage providers**: Add custom storage implementations
5. **Scale for production**: Configure clustering, monitoring, security

## 🤝 Contributing

Found issues or have improvements? See the main project repository for contribution guidelines.

## 📄 License

This sample application is part of the Critter.Analytics project and uses the same license.