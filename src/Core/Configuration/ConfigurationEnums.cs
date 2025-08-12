namespace Critter.Analytics.Core.Configuration
{
  /// <summary>
  /// Storage provider types
  /// </summary>
  public enum StorageProvider
  {
    Local,
    LocalFileSystem,
    S3,
    AzureBlob,
    GoogleCloud
  }
  
  /// <summary>
  /// Property filter operators for event filtering
  /// </summary>
  public enum PropertyFilterOperator
  {
    Equals,
    NotEquals,
    GreaterThan,
    GreaterThanOrEqual,
    LessThan,
    LessThanOrEqual,
    Contains,
    StartsWith,
    EndsWith,
    In,
    NotIn
  }

  /// <summary>
  /// Schema evolution strategies for aggregate export
  /// </summary>
  public enum SchemaEvolutionStrategy
  {
    /// <summary>
    /// Add new columns, preserve existing
    /// </summary>
    AddColumns,
    
    /// <summary>
    /// Version the schema separately
    /// </summary>
    VersionedSchema,
    
    /// <summary>
    /// Merge compatible changes
    /// </summary>
    MergeCompatible,
    
    /// <summary>
    /// Strict - no evolution allowed
    /// </summary>
    Strict
  }
}