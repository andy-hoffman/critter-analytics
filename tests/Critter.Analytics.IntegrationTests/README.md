# Integration Tests

## Prerequisites

The integration tests require a PostgreSQL instance running locally. You can start one using Docker Compose:

```bash
# From the repository root
docker-compose -f docker-compose.test.yml up -d
```

This will start PostgreSQL on the standard port 5432 with:
- Username: `postgres`
- Password: `postgres`
- Database: `analytics_test` (will be created automatically)

## Running Tests

```bash
# Run all integration tests
dotnet test tests/Critter.Analytics.IntegrationTests

# Run with detailed output
dotnet test tests/Critter.Analytics.IntegrationTests --logger "console;verbosity=detailed"
```

## Cleanup

Stop the PostgreSQL container when done:

```bash
docker-compose -f docker-compose.test.yml down

# To also remove the volume (clean database)
docker-compose -f docker-compose.test.yml down -v
```

## Notes

- Tests assume PostgreSQL is available on `localhost:5432`
- Each test class cleans the database before running
- The test database `analytics_test` is created automatically if it doesn't exist
- No TestContainers are used - just a standard PostgreSQL instance
