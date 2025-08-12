using FluentValidation.Results;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Interface for configuration validation
  /// </summary>
  public interface IConfigurationValidator<T>
  {
    ValidationResult Validate(T instance);
    Task<ValidationResult> ValidateAsync(T instance, CancellationToken cancellationToken = default);
  }
}