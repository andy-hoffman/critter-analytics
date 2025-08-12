using FluentValidation;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Validator for storage configuration with comprehensive provider-specific rules
  /// </summary>
  public class StorageOptionsValidator : AbstractValidator<StorageOptions>
  {
    public StorageOptionsValidator()
    {
      RuleFor(x => x.Provider)
        .IsInEnum()
        .WithMessage("Storage provider must be a valid provider type");

      // Connection string is optional for S3 (can use IAM roles or environment variables)
      RuleFor(x => x.ConnectionString)
        .NotEmpty()
        .When(x => x.Provider == StorageProvider.AzureBlob || x.Provider == StorageProvider.GoogleCloud)
        .WithMessage("Connection string is required for Azure Blob and Google Cloud storage providers");

      // S3-specific validation
      When(x => x.Provider == StorageProvider.S3, () =>
      {
        RuleFor(x => x.BucketName)
          .NotEmpty()
          .WithMessage("Bucket name is required for S3 storage")
          .Matches(@"^[a-z0-9][a-z0-9\-]{1,61}[a-z0-9]$")
          .WithMessage("S3 bucket name must follow AWS naming conventions (lowercase, alphanumeric, hyphens, 3-63 characters)");

        RuleFor(x => x.Region)
          .NotEmpty()
          .WithMessage("AWS region is required for S3 storage");

        RuleFor(x => x.Prefix)
          .Must(prefix => string.IsNullOrEmpty(prefix) || !prefix.StartsWith('/'))
          .WithMessage("S3 prefix cannot start with a forward slash");
      });

      // Azure-specific validation
      When(x => x.Provider == StorageProvider.AzureBlob, () =>
      {
        RuleFor(x => x.ContainerName)
          .NotEmpty()
          .WithMessage("Container name is required for Azure Blob storage")
          .Matches(@"^[a-z0-9][a-z0-9\-]{1,61}[a-z0-9]$")
          .WithMessage("Azure container name must be lowercase, alphanumeric, hyphens allowed, 3-63 characters");
      });

      // Google Cloud-specific validation
      When(x => x.Provider == StorageProvider.GoogleCloud, () =>
      {
        RuleFor(x => x.BucketName)
          .NotEmpty()
          .WithMessage("Bucket name is required for Google Cloud storage");

        RuleFor(x => x.ProjectId)
          .NotEmpty()
          .WithMessage("Project ID is required for Google Cloud storage");
      });

      // Local storage validation
      When(x => x.Provider == StorageProvider.Local || x.Provider == StorageProvider.LocalFileSystem, () =>
      {
        RuleFor(x => x.LocalPath)
          .NotEmpty()
          .WithMessage("Local path is required for local file storage")
          .Must(IsValidPath)
          .WithMessage("Local path must be a valid directory path");
      });

      // General validation
      RuleFor(x => x.MaxRetryAttempts)
        .GreaterThanOrEqualTo(0)
        .LessThanOrEqualTo(10)
        .WithMessage("Max retry attempts must be between 0 and 10");

      RuleFor(x => x.RetryDelay)
        .GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(100))
        .LessThanOrEqualTo(TimeSpan.FromMinutes(5))
        .WithMessage("Retry delay must be between 100ms and 5 minutes");

      RuleFor(x => x.Timeout)
        .GreaterThan(TimeSpan.Zero)
        .LessThanOrEqualTo(TimeSpan.FromHours(1))
        .WithMessage("Timeout must be between 1ms and 1 hour");

      // Performance settings validation
      RuleFor(x => x.MaxConcurrentUploads)
        .GreaterThan(0)
        .LessThanOrEqualTo(50)
        .WithMessage("Max concurrent uploads must be between 1 and 50");

      RuleFor(x => x.BufferSize)
        .GreaterThan(1024) // 1KB minimum
        .LessThanOrEqualTo(100 * 1024 * 1024) // 100MB maximum
        .WithMessage("Buffer size must be between 1KB and 100MB");

      RuleFor(x => x.PartSize)
        .GreaterThanOrEqualTo(5 * 1024 * 1024) // 5MB minimum for multipart
        .LessThanOrEqualTo(100 * 1024 * 1024) // 100MB maximum
        .When(x => x.EnableMultipartUpload)
        .WithMessage("Part size for multipart upload must be between 5MB and 100MB");
    }

    private static bool IsValidPath(string? path)
    {
      if (string.IsNullOrEmpty(path))
        return false;

      try
      {
        // Accept relative or absolute paths
        var _ = Path.GetFullPath(path);
        return true;
      }
      catch
      {
        return false;
      }
    }
  }
}