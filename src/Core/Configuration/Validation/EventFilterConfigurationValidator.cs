using FluentValidation;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Validator for event filter configuration with security and performance considerations
  /// </summary>
  public class EventFilterConfigurationValidator : AbstractValidator<EventFilterConfiguration>
  {
    public EventFilterConfigurationValidator()
    {
      // Include patterns validation
      RuleForEach(x => x.IncludeEventTypes)
        .NotEmpty()
        .WithMessage("Event type patterns cannot be empty")
        .Must(BeValidEventTypePattern)
        .WithMessage("Event type pattern must be a valid type name or wildcard pattern");

      // Exclude patterns validation
      RuleForEach(x => x.ExcludeEventTypes)
        .NotEmpty()
        .WithMessage("Event type patterns cannot be empty")
        .Must(BeValidEventTypePattern)
        .WithMessage("Event type pattern must be a valid type name or wildcard pattern");

      // Stream inclusion validation
      RuleForEach(x => x.IncludeStreamIds)
        .NotEmpty()
        .WithMessage("Stream ID patterns cannot be empty")
        .Must(BeValidStreamIdPattern)
        .WithMessage("Stream ID pattern must be a valid GUID, string, or wildcard pattern");

      // Stream exclusion validation
      RuleForEach(x => x.ExcludeStreamIds)
        .NotEmpty()
        .WithMessage("Stream ID patterns cannot be empty")
        .Must(BeValidStreamIdPattern)
        .WithMessage("Stream ID pattern must be a valid GUID, string, or wildcard pattern");

      // Aggregate type validation
      RuleForEach(x => x.IncludeAggregateTypes)
        .NotEmpty()
        .WithMessage("Aggregate type patterns cannot be empty")
        .Must(BeValidTypePattern)
        .WithMessage("Aggregate type pattern must be a valid type name or wildcard pattern");

      RuleForEach(x => x.ExcludeAggregateTypes)
        .NotEmpty()
        .WithMessage("Aggregate type patterns cannot be empty")
        .Must(BeValidTypePattern)
        .WithMessage("Aggregate type pattern must be a valid type name or wildcard pattern");

      // Property filter validation
      When(x => x.PropertyFilters != null, () =>
      {
        RuleForEach(x => x.PropertyFilters!)
          .SetValidator(new PropertyFilterValidator());
      });

      // Date range validation
      When(x => x.StartDate.HasValue && x.EndDate.HasValue, () =>
      {
        RuleFor(x => x.EndDate!.Value)
          .GreaterThan(x => x.StartDate!.Value)
          .WithMessage("End date must be after start date");
      });

      // Date range reasonableness
      When(x => x.StartDate.HasValue, () =>
      {
        RuleFor(x => x.StartDate!.Value)
          .GreaterThan(DateTime.UtcNow.AddYears(-10))
          .WithMessage("Start date should not be more than 10 years in the past")
          .WithSeverity(Severity.Warning);
      });

      When(x => x.EndDate.HasValue, () =>
      {
        RuleFor(x => x.EndDate!.Value)
          .LessThanOrEqualTo(DateTime.UtcNow.AddDays(1))
          .WithMessage("End date should not be in the future")
          .WithSeverity(Severity.Warning);
      });

      // Minimum version validation
      RuleFor(x => x.MinimumVersion)
        .GreaterThanOrEqualTo(1)
        .When(x => x.MinimumVersion.HasValue)
        .WithMessage("Minimum version must be at least 1");

      // Maximum version validation
      RuleFor(x => x.MaximumVersion)
        .GreaterThan(x => x.MinimumVersion)
        .When(x => x.MinimumVersion.HasValue && x.MaximumVersion.HasValue)
        .WithMessage("Maximum version must be greater than minimum version");

      // Performance warnings
      RuleFor(x => x.IncludeEventTypes.Count + x.ExcludeEventTypes.Count)
        .LessThanOrEqualTo(100)
        .WithMessage("Too many event type filters may impact performance")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.IncludeStreamIds.Count + x.ExcludeStreamIds.Count)
        .LessThanOrEqualTo(1000)
        .WithMessage("Too many stream ID filters may impact performance")
        .WithSeverity(Severity.Warning);

      // Security validation - prevent overly permissive filters
      RuleFor(x => x)
        .Must(NotBeOverlyPermissive)
        .WithMessage("Filter configuration is overly permissive and may export sensitive data")
        .WithSeverity(Severity.Warning);

      // Logical consistency validation
      RuleFor(x => x)
        .Must(HaveConsistentFilters)
        .WithMessage("Filter configuration has conflicting include/exclude patterns");
    }

    private static bool BeValidEventTypePattern(string pattern)
    {
      if (string.IsNullOrWhiteSpace(pattern))
        return false;

      // Allow wildcards (* and ?)
      if (pattern.Contains('*') || pattern.Contains('?'))
        return true;

      // Validate as potential type name
      return IsValidTypeName(pattern);
    }

    private static bool BeValidStreamIdPattern(string pattern)
    {
      if (string.IsNullOrWhiteSpace(pattern))
        return false;

      // Allow wildcards
      if (pattern.Contains('*') || pattern.Contains('?'))
        return true;

      // Try to parse as GUID
      if (Guid.TryParse(pattern, out _))
        return true;

      // Allow any non-empty string as stream ID
      return pattern.Length > 0;
    }

    private static bool BeValidTypePattern(string pattern)
    {
      if (string.IsNullOrWhiteSpace(pattern))
        return false;

      // Allow wildcards
      if (pattern.Contains('*') || pattern.Contains('?'))
        return true;

      return IsValidTypeName(pattern);
    }

    private static bool IsValidTypeName(string typeName)
    {
      // Basic validation for .NET type names
      if (string.IsNullOrWhiteSpace(typeName))
        return false;

      // Must start with letter or underscore
      if (!char.IsLetter(typeName[0]) && typeName[0] != '_')
        return false;

      // Can contain letters, digits, underscores, dots (for namespaces)
      return typeName.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '+');
    }

    private static bool NotBeOverlyPermissive(EventFilterConfiguration config)
    {
      // Check if all events are included without any meaningful filters
      var hasIncludeFilters = config.IncludeEventTypes.Any() || 
                             config.IncludeStreamIds.Any() || 
                             config.IncludeAggregateTypes.Any();

      var hasExcludeFilters = config.ExcludeEventTypes.Any() || 
                             config.ExcludeStreamIds.Any() || 
                             config.ExcludeAggregateTypes.Any();

      var hasDateFilters = config.StartDate.HasValue || config.EndDate.HasValue;
      var hasVersionFilters = config.MinimumVersion.HasValue || config.MaximumVersion.HasValue;
      var hasPropertyFilters = config.PropertyFilters?.Any() == true;

      // If no filters are specified, it's overly permissive
      return hasIncludeFilters || hasExcludeFilters || hasDateFilters || hasVersionFilters || hasPropertyFilters;
    }

    private static bool HaveConsistentFilters(EventFilterConfiguration config)
    {
      // Check for obvious conflicts between include and exclude patterns
      // This is a basic check - more sophisticated logic could be added
      
      foreach (var includePattern in config.IncludeEventTypes)
      {
        foreach (var excludePattern in config.ExcludeEventTypes)
        {
          // If patterns are identical, there's a conflict
          if (includePattern.Equals(excludePattern, StringComparison.OrdinalIgnoreCase))
            return false;
        }
      }

      return true;
    }
  }

  /// <summary>
  /// Validator for property filters
  /// </summary>
  public class PropertyFilterValidator : AbstractValidator<PropertyFilter>
  {
    public PropertyFilterValidator()
    {
      RuleFor(x => x.PropertyPath)
        .NotEmpty()
        .WithMessage("Property path cannot be empty")
        .Must(BeValidPropertyPath)
        .WithMessage("Property path must be a valid dot-separated property path");

      RuleFor(x => x.Operator)
        .IsInEnum()
        .WithMessage("Property filter operator must be a valid comparison operator");

      RuleFor(x => x.Value)
        .NotNull()
        .WithMessage("Property filter value cannot be null");

      // Type-specific validation
      When(x => x.Operator == PropertyFilterOperator.In || x.Operator == PropertyFilterOperator.NotIn, () =>
      {
        RuleFor(x => x.Value)
          .Must(BeCollectionType)
          .WithMessage("Value must be a collection when using In or NotIn operators");
      });

      When(x => x.Operator == PropertyFilterOperator.Contains || x.Operator == PropertyFilterOperator.StartsWith || x.Operator == PropertyFilterOperator.EndsWith, () =>
      {
        RuleFor(x => x.Value)
          .Must(value => value is string)
          .WithMessage("Value must be a string when using string operators");
      });
    }

    private static bool BeValidPropertyPath(string propertyPath)
    {
      if (string.IsNullOrWhiteSpace(propertyPath))
        return false;

      var parts = propertyPath.Split('.');
      return parts.All(part => !string.IsNullOrWhiteSpace(part) && 
                               char.IsLetter(part[0]) && 
                               part.All(c => char.IsLetterOrDigit(c) || c == '_'));
    }

    private static bool BeCollectionType(object value)
    {
      if (value == null)
        return false;

      var type = value.GetType();
      return type.IsArray || (type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type));
    }
  }
}