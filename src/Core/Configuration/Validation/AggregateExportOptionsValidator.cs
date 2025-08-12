using FluentValidation;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Validator for aggregate export configuration with performance and data integrity considerations
  /// </summary>
  public class AggregateExportOptionsValidator : AbstractValidator<AggregateExportOptions>
  {
    public AggregateExportOptionsValidator()
    {
      // Batch size validation
      RuleFor(x => x.BatchSize)
        .GreaterThan(10)
        .WithMessage("Batch size must be greater than 10 for efficiency")
        .LessThanOrEqualTo(50_000)
        .WithMessage("Batch size should not exceed 50,000 to avoid memory issues");

      // Optimal batch size recommendations
      RuleFor(x => x.BatchSize)
        .GreaterThanOrEqualTo(100)
        .WithMessage("Batch size should be at least 100 for optimal performance")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.BatchSize)
        .LessThanOrEqualTo(10_000)
        .WithMessage("Batch size should not exceed 10,000 for optimal memory usage")
        .WithSeverity(Severity.Warning);

      // Max parallel queries validation
      RuleFor(x => x.MaxParallelQueries)
        .GreaterThan(0)
        .WithMessage("Max parallel queries must be greater than 0")
        .LessThanOrEqualTo(10)
        .WithMessage("Max parallel queries should not exceed 10 to avoid database overload");

      // Optimal parallelism recommendations
      RuleFor(x => x.MaxParallelQueries)
        .LessThanOrEqualTo(Environment.ProcessorCount)
        .WithMessage($"Max parallel queries should not exceed CPU core count ({Environment.ProcessorCount})")
        .WithSeverity(Severity.Warning);

      // Query timeout validation
      RuleFor(x => x.QueryTimeout)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Query timeout must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(30))
        .WithMessage("Query timeout should not exceed 30 minutes");

      // Recommended query timeout range
      RuleFor(x => x.QueryTimeout)
        .GreaterThanOrEqualTo(TimeSpan.FromSeconds(30))
        .WithMessage("Query timeout should be at least 30 seconds for complex queries")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.QueryTimeout)
        .LessThanOrEqualTo(TimeSpan.FromMinutes(5))
        .WithMessage("Query timeout should not exceed 5 minutes for responsive exports")
        .WithSeverity(Severity.Warning);

      // Memory limit validation
      RuleFor(x => x.MaxMemoryUsageBytes)
        .GreaterThan(50 * 1024 * 1024) // 50MB minimum
        .WithMessage("Max memory usage must be at least 50MB")
        .LessThanOrEqualTo(4L * 1024 * 1024 * 1024) // 4GB maximum
        .WithMessage("Max memory usage should not exceed 4GB");

      // Compression validation
      When(x => x.EnableCompression, () =>
      {
        RuleFor(x => x.CompressionLevel)
          .InclusiveBetween(1, 9)
          .WithMessage("Compression level must be between 1 (fastest) and 9 (best compression)");

        // Optimal compression recommendations
        RuleFor(x => x.CompressionLevel)
          .InclusiveBetween(4, 6)
          .WithMessage("Compression level between 4-6 provides good balance of speed and compression")
          .WithSeverity(Severity.Info);
      });

      // Change tracking validation
      When(x => x.EnableChangeTracking, () =>
      {
        RuleFor(x => x.ChangeTrackingFields)
          .NotEmpty()
          .WithMessage("Change tracking fields must be specified when change tracking is enabled");

        RuleForEach(x => x.ChangeTrackingFields)
          .NotEmpty()
          .WithMessage("Change tracking field names cannot be empty")
          .Must(BeValidFieldName)
          .WithMessage("Change tracking field must be a valid property name");
      });

      // Snapshot retention validation
      When(x => x.RetainSnapshots, () =>
      {
        RuleFor(x => x.SnapshotRetentionDays)
          .GreaterThan(0)
          .WithMessage("Snapshot retention days must be greater than 0 when retention is enabled")
          .LessThanOrEqualTo(3650) // 10 years
          .WithMessage("Snapshot retention should not exceed 10 years");

        RuleFor(x => x.MaxSnapshotsPerAggregate)
          .GreaterThan(0)
          .WithMessage("Max snapshots per aggregate must be greater than 0 when retention is enabled")
          .LessThanOrEqualTo(1000)
          .WithMessage("Max snapshots per aggregate should not exceed 1000");
      });

      // Include/exclude type validation
      RuleForEach(x => x.IncludeTypes)
        .Must(type => type != null)
        .WithMessage("Include type must not be null");

      RuleForEach(x => x.ExcludeTypes)
        .Must(type => type != null)
        .WithMessage("Exclude type must not be null");

      // Logical consistency validation
      RuleFor(x => x)
        .Must(HaveConsistentTypeFilters)
        .WithMessage("Include and exclude type filters have conflicting patterns");

      // Performance impact validation
      RuleFor(x => x)
        .Must(ValidatePerformanceImpact)
        .WithMessage("Configuration may cause performance issues")
        .WithSeverity(Severity.Warning);

      // Partitioning validation
      When(x => x.EnablePartitioning, () =>
      {
        RuleFor(x => x.PartitionField)
          .NotEmpty()
          .WithMessage("Partition field is required when partitioning is enabled")
          .Must(BeValidFieldName)
          .WithMessage("Partition field must be a valid property name");

        RuleFor(x => x.PartitionsPerFile)
          .GreaterThan(0)
          .WithMessage("Partitions per file must be greater than 0")
          .LessThanOrEqualTo(1000)
          .WithMessage("Partitions per file should not exceed 1000");
      });

      // Deduplication validation
      When(x => x.EnableDeduplication, () =>
      {
        RuleFor(x => x.DeduplicationFields)
          .NotEmpty()
          .WithMessage("Deduplication fields must be specified when deduplication is enabled");

        RuleForEach(x => x.DeduplicationFields)
          .NotEmpty()
          .WithMessage("Deduplication field names cannot be empty")
          .Must(BeValidFieldName)
          .WithMessage("Deduplication field must be a valid property name");
      });

      // Schema evolution validation
      When(x => x.EnableSchemaEvolution, () =>
      {
        RuleFor(x => x.SchemaEvolutionStrategy)
          .IsInEnum()
          .WithMessage("Schema evolution strategy must be a valid strategy");

        RuleFor(x => x.SchemaVersionField)
          .NotEmpty()
          .WithMessage("Schema version field is required when schema evolution is enabled")
          .Must(BeValidFieldName)
          .WithMessage("Schema version field must be a valid property name");
      });
    }

    private static bool BeValidFieldName(string fieldName)
    {
      if (string.IsNullOrWhiteSpace(fieldName))
        return false;

      // Allow dot notation for nested properties
      var parts = fieldName.Split('.');
      return parts.All(part => 
        !string.IsNullOrWhiteSpace(part) && 
        char.IsLetter(part[0]) && 
        part.All(c => char.IsLetterOrDigit(c) || c == '_'));
    }

    private static bool BeValidTypeName(string typeName)
    {
      if (string.IsNullOrWhiteSpace(typeName))
        return false;

      // Allow wildcards
      if (typeName.Contains('*') || typeName.Contains('?'))
        return true;

      // Basic validation for .NET type names
      return char.IsLetter(typeName[0]) && 
             typeName.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '+');
    }

    private static bool HaveConsistentTypeFilters(AggregateExportOptions options)
    {
      // Check for direct conflicts between include and exclude patterns
      foreach (var includeType in options.IncludeTypes)
      {
        foreach (var excludeType in options.ExcludeTypes)
        {
          if (object.Equals(includeType, excludeType))
            return false;
        }
      }
      return true;
    }

    private static bool ValidatePerformanceImpact(AggregateExportOptions options)
    {
      // Estimate memory usage based on batch size
      var estimatedMemoryPerBatch = options.BatchSize * 1024; // Assume 1KB per aggregate
      var totalEstimatedMemory = estimatedMemoryPerBatch * options.MaxParallelQueries;

      // Check if this exceeds the configured memory limit
      if (totalEstimatedMemory > options.MaxMemoryUsageBytes * 0.9) // 90% threshold
        return false;

      // Check for potentially slow configurations
      if (options.EnableChangeTracking && options.ChangeTrackingFields.Count > 20)
        return false;

      if (options.EnableDeduplication && options.DeduplicationFields.Count > 10)
        return false;

      return true;
    }
  }
}