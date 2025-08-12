using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Configuration.Profiles
{
  /// <summary>
  /// Manages configuration profiles and automatic profile detection
  /// </summary>
  public class ConfigurationProfileManager
  {
    private readonly ILogger<ConfigurationProfileManager> _logger;
    private readonly Dictionary<EnvironmentType, ConfigurationProfile> _profiles;

    public ConfigurationProfileManager(ILogger<ConfigurationProfileManager> logger)
    {
      _logger = logger;
      _profiles = new Dictionary<EnvironmentType, ConfigurationProfile>
      {
        { EnvironmentType.Development, new DevelopmentProfile() },
        { EnvironmentType.Staging, new StagingProfile() },
        { EnvironmentType.Production, new ProductionProfile() },
        { EnvironmentType.Testing, new TestingProfile() }
      };
    }

    /// <summary>
    /// Get the appropriate configuration profile for the current environment
    /// </summary>
    public ConfigurationProfile GetProfile(EnvironmentType? environmentType = null)
    {
      var env = environmentType ?? DetectEnvironment();
      
      if (_profiles.TryGetValue(env, out var profile))
      {
        _logger.LogInformation("Using configuration profile: {ProfileName} for environment: {Environment}", 
          profile.Name, env);
        return profile;
      }

      throw new InvalidOperationException($"No configuration profile found for environment: {env}");
    }

    /// <summary>
    /// Register a custom configuration profile
    /// </summary>
    public void RegisterProfile(ConfigurationProfile profile)
    {
      _profiles[profile.Environment] = profile;
      _logger.LogInformation("Registered custom configuration profile: {ProfileName} for environment: {Environment}", 
        profile.Name, profile.Environment);
    }

    /// <summary>
    /// Get all available profiles
    /// </summary>
    public IReadOnlyDictionary<EnvironmentType, ConfigurationProfile> GetAllProfiles()
    {
      return _profiles.AsReadOnly();
    }

    /// <summary>
    /// Configure analytics options using the appropriate profile
    /// </summary>
    public AnalyticsOptions ConfigureWithProfile(EnvironmentType? environmentType = null)
    {
      var profile = GetProfile(environmentType);
      var builder = new AnalyticsOptionsBuilder();
      
      _logger.LogInformation("Configuring analytics with profile: {ProfileName}", profile.Name);
      
      try
      {
        profile.Configure(builder);
        var options = builder.Build();
        
        // Additional profile-specific validation
        profile.ValidateForEnvironment(options);
        
        _logger.LogInformation("Successfully configured analytics with profile: {ProfileName}", profile.Name);
        return options;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to configure analytics with profile: {ProfileName}", profile.Name);
        throw;
      }
    }

    /// <summary>
    /// Detect the current environment automatically
    /// </summary>
    private EnvironmentType DetectEnvironment()
    {
      // Check environment variables in order of precedence
      var envVar = System.Environment.GetEnvironmentVariable("ANALYTICS_ENVIRONMENT") ??
                  System.Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ??
                  System.Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ??
                  System.Environment.GetEnvironmentVariable("ENVIRONMENT");

      if (!string.IsNullOrEmpty(envVar))
      {
        if (Enum.TryParse<EnvironmentType>(envVar, true, out var parsedEnv))
        {
          _logger.LogInformation("Environment detected from environment variable: {Environment}", parsedEnv);
          return parsedEnv;
        }

        // Handle common environment variable values
        var normalizedEnv = envVar.ToLowerInvariant();
        var environmentType = normalizedEnv switch
        {
          "dev" or "development" or "local" => EnvironmentType.Development,
          "stage" or "staging" or "test" => EnvironmentType.Staging,
          "prod" or "production" => EnvironmentType.Production,
          "testing" or "unittest" or "integrationtest" => EnvironmentType.Testing,
          _ => (EnvironmentType?)null
        };

        if (environmentType.HasValue)
        {
          _logger.LogInformation("Environment detected from normalized environment variable: {Environment}", environmentType.Value);
          return environmentType.Value;
        }
      }

      // Check for common development indicators
      if (IsRunningInDevelopment())
      {
        _logger.LogInformation("Development environment detected from runtime indicators");
        return EnvironmentType.Development;
      }

      // Check for testing indicators
      if (IsRunningInTests())
      {
        _logger.LogInformation("Testing environment detected from runtime indicators");
        return EnvironmentType.Testing;
      }

      // Default to development for safety
      _logger.LogWarning("Could not determine environment, defaulting to Development");
      return EnvironmentType.Development;
    }

    private static bool IsRunningInDevelopment()
    {
      // Check for development indicators
      var isDevelopment = System.Diagnostics.Debugger.IsAttached ||
                         System.Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == null ||
                         Directory.Exists(".git") ||
                         Directory.Exists("src") ||
                         File.Exists("*.sln");

      return isDevelopment;
    }

    private static bool IsRunningInTests()
    {
      // Check for test framework indicators
      var testFrameworks = new[]
      {
        "xunit",
        "nunit", 
        "mstest",
        "Microsoft.VisualStudio.TestPlatform"
      };

      var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
      return loadedAssemblies.Any(assembly => 
        testFrameworks.Any(framework => 
          assembly.FullName?.Contains(framework, StringComparison.OrdinalIgnoreCase) == true));
    }
  }
}