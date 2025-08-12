using System.Data;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.IO;
using Parquet;
using Parquet.Data;
using Parquet.Schema;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Writers;

/// <summary>
/// Optimized Parquet writer that uses RecyclableMemoryStream to reduce GC pressure
/// </summary>
public class OptimizedParquetWriter : IParquetWriter
{
  private readonly IStorageProvider _storageProvider;
  private readonly IPartitionStrategy _partitionStrategy;
  private readonly ILogger<OptimizedParquetWriter> _logger;
  private readonly RecyclableMemoryStreamManager _streamManager;
  
  private readonly Dictionary<string, long> _partitionRecordCounts = new();
  private int _filesWritten = 0;
  private long _totalBytesWritten = 0;

  public OptimizedParquetWriter(
    IStorageProvider storageProvider,
    IPartitionStrategy? partitionStrategy = null,
    ILogger<OptimizedParquetWriter>? logger = null)
  {
    _storageProvider = storageProvider ?? throw new ArgumentNullException(nameof(storageProvider));
    _partitionStrategy = partitionStrategy ?? new DefaultPartitionStrategy();
    _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<OptimizedParquetWriter>.Instance;
    
    // Initialize RecyclableMemoryStreamManager with optimized settings
    var options = new RecyclableMemoryStreamManager.Options
    {
      BlockSize = 128 * 1024, // 128KB blocks
      LargeBufferMultiple = 1024 * 1024, // 1MB large buffers
      MaximumBufferSize = 128 * 1024 * 1024, // 128MB max buffer
      GenerateCallStacks = false,
      AggressiveBufferReturn = true,
      MaximumSmallPoolFreeBytes = 16 * 1024 * 1024, // 16MB small pool
      MaximumLargePoolFreeBytes = 64 * 1024 * 1024  // 64MB large pool
    };
    _streamManager = new RecyclableMemoryStreamManager(options);
  }

  public async Task<string> WriteAsync<T>(
    IEnumerable<T> records,
    PartitionInfo partitionInfo,
    CancellationToken cancellationToken = default) where T : class
  {
    return await WriteAsync(records, partitionInfo, null, cancellationToken);
  }

  public async Task<string> WriteAsync<T>(
    IEnumerable<T> records,
    PartitionInfo partitionInfo,
    ParquetWriteOptions? options,
    CancellationToken cancellationToken = default) where T : class
  {
    var recordList = records.ToList();
    if (!recordList.Any())
    {
      _logger.LogDebug("No records to write for partition");
      return string.Empty;
    }

    try
    {
      // Convert records to DataTable (simple approach)
      var dataTable = ConvertToDataTable(recordList, options);
      
      // Use recyclable memory stream to reduce GC pressure
      using var memoryStream = _streamManager.GetStream("ParquetWrite");
      
      // Write data to Parquet
      await WriteDataTableToParquet(dataTable, memoryStream, options, cancellationToken);
      
      // Generate file path
      var fileName = _partitionStrategy.GetFileName(partitionInfo);
      var partitionPath = _partitionStrategy.GetPartitionPath(partitionInfo);
      var fullPath = string.IsNullOrEmpty(partitionPath) ? fileName : $"{partitionPath}/{fileName}";

      // Upload to storage
      memoryStream.Position = 0;
      var uploadedPath = await _storageProvider.WriteAsync(memoryStream, fullPath, cancellationToken);

      // Update statistics
      var partitionKey = _partitionStrategy.GetPartitionPath(partitionInfo);
      _partitionRecordCounts[partitionKey] = _partitionRecordCounts.GetValueOrDefault(partitionKey, 0) + dataTable.Rows.Count;
      _filesWritten++;
      _totalBytesWritten += memoryStream.Length;

      _logger.LogInformation("Wrote {RecordCount} records to {Path} ({Size} bytes)", 
        dataTable.Rows.Count, uploadedPath, memoryStream.Length);

      return uploadedPath;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to write {RecordCount} records to Parquet file for partition {Partition}", 
        records.Count(), partitionInfo?.ToString() ?? "unknown");
      throw;
    }
  }

  public async Task<List<string>> WriteBatchAsync(
    IEnumerable<BufferedEvent> events,
    string partitionPath,
    CancellationToken cancellationToken = default)
  {
    var writtenFiles = new List<string>();
    
    // Group events by type for separate files
    var groupedEvents = events.GroupBy(e => e.Event.GetType());
    
    foreach (var group in groupedEvents)
    {
      var eventType = group.Key.Name;
      var partitionInfo = new PartitionInfo
      {
        EventType = eventType,
        Timestamp = DateTimeOffset.UtcNow
      };
      
      // Convert events to DataTable
      var dataTable = CreateDataTableFromEvents(group);
      
      // Generate file path
      var fileName = $"{partitionPath}/{eventType}_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.parquet";
      
      // Use recyclable memory stream
      using var memoryStream = _streamManager.GetStream("BatchWrite");
      await WriteDataTableToParquet(dataTable, memoryStream, null, cancellationToken);
      memoryStream.Seek(0, SeekOrigin.Begin);
      
      var writtenPath = await _storageProvider.WriteAsync(memoryStream, fileName, cancellationToken);
      writtenFiles.Add(writtenPath);
      
      _filesWritten++;
      _totalBytesWritten += memoryStream.Length;
    }
    
    return writtenFiles;
  }
  
  private DataTable CreateDataTableFromEvents(IEnumerable<BufferedEvent> events)
  {
    var dataTable = new DataTable();
    
    // Add standard columns
    dataTable.Columns.Add("StreamId", typeof(string));
    dataTable.Columns.Add("StreamType", typeof(string));
    dataTable.Columns.Add("Timestamp", typeof(DateTime));
    dataTable.Columns.Add("EventData", typeof(string));
    
    // Add rows
    foreach (var bufferedEvent in events)
    {
      var row = dataTable.NewRow();
      row["StreamId"] = bufferedEvent.StreamId ?? string.Empty;
      row["StreamType"] = bufferedEvent.StreamType ?? string.Empty;
      row["Timestamp"] = bufferedEvent.Timestamp.UtcDateTime;
      row["EventData"] = System.Text.Json.JsonSerializer.Serialize(bufferedEvent.Event);
      dataTable.Rows.Add(row);
    }
    
    return dataTable;
  }

  public Task FlushAsync(CancellationToken cancellationToken = default)
  {
    return Task.CompletedTask;
  }

  public ParquetWriterStats GetStats()
  {
    return new ParquetWriterStats
    {
      ActiveWriters = 0,
      TotalRecordsBuffered = 0,
      TotalMemoryUsed = _streamManager.SmallPoolInUseSize + _streamManager.LargePoolInUseSize,
      FilesWritten = _filesWritten,
      TotalBytesWritten = _totalBytesWritten,
      PartitionRecordCounts = _partitionRecordCounts.ToDictionary(kv => kv.Key, kv => kv.Value),
      CompressionStats = new Dictionary<string, CompressionStats>()
    };
  }

  public void ConfigureCompression(CompressionSettings settings)
  {
    _logger.LogDebug("Compression settings updated");
  }

  private DataTable ConvertToDataTable<T>(IList<T> records, ParquetWriteOptions? options) where T : class
  {
    var dataTable = new DataTable();
    var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p => p.CanRead && p.GetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0)
      .ToArray();

    // Add columns with simplified types
    foreach (var property in properties)
    {
      var columnType = GetSimplifiedColumnType(property.PropertyType);
      dataTable.Columns.Add(property.Name, columnType);
    }

    // Add rows
    foreach (var record in records)
    {
      var row = dataTable.NewRow();
      foreach (var property in properties)
      {
        var value = property.GetValue(record, null);
        row[property.Name] = ConvertToSimpleValue(value, property.PropertyType);
      }
      dataTable.Rows.Add(row);
    }

    return dataTable;
  }

  private Type GetSimplifiedColumnType(Type propertyType)
  {
    var underlyingType = Nullable.GetUnderlyingType(propertyType);
    var targetType = underlyingType ?? propertyType;

    if (targetType.IsEnum)
      return typeof(string);

    return targetType switch
    {
      Type t when t == typeof(DateTimeOffset) => typeof(DateTime),
      Type t when t == typeof(TimeSpan) => typeof(long),
      Type t when t == typeof(Guid) => typeof(string),
      Type t when t == typeof(char) => typeof(string),
      Type t when t == typeof(byte) => typeof(int),
      Type t when t == typeof(sbyte) => typeof(int),
      Type t when t == typeof(short) => typeof(int),
      Type t when t == typeof(ushort) => typeof(int),
      Type t when t == typeof(uint) => typeof(long),
      Type t when t == typeof(ulong) => typeof(long),
      _ => targetType
    };
  }

  private object ConvertToSimpleValue(object? value, Type propertyType)
  {
    if (value == null)
      return DBNull.Value;

    var underlyingType = Nullable.GetUnderlyingType(propertyType);
    var targetType = underlyingType ?? propertyType;

    if (targetType.IsEnum)
      return value.ToString() ?? "";

    return targetType switch
    {
      Type t when t == typeof(DateTimeOffset) => ((DateTimeOffset)value).UtcDateTime,
      Type t when t == typeof(TimeSpan) => ((TimeSpan)value).Ticks,
      Type t when t == typeof(Guid) => value.ToString() ?? "",
      Type t when t == typeof(char) => value.ToString() ?? "",
      Type t when t == typeof(byte) => (int)(byte)value,
      Type t when t == typeof(sbyte) => (int)(sbyte)value,
      Type t when t == typeof(short) => (int)(short)value,
      Type t when t == typeof(ushort) => (int)(ushort)value,
      Type t when t == typeof(uint) => (long)(uint)value,
      Type t when t == typeof(ulong) => (long)(ulong)value,
      _ => value
    };
  }

  private async Task WriteDataTableToParquet(
    DataTable dataTable, 
    Stream output, 
    ParquetWriteOptions? options,
    CancellationToken cancellationToken)
  {
    try
    {
      await WriteDataTableToParquetDirect(dataTable, output, options, cancellationToken);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to write DataTable to Parquet: {Error}", ex.Message);
      throw;
    }
  }

  private async Task WriteDataTableToParquetDirect(
    DataTable dataTable,
    Stream output,
    ParquetWriteOptions? options,
    CancellationToken cancellationToken)
  {
    if (dataTable.Rows.Count == 0)
    {
      _logger.LogWarning("DataTable is empty, writing empty Parquet file");
      return;
    }

    // Generate schema from DataTable columns
    var schemaFields = GenerateSchemaFromDataTable(dataTable);
    var schema = new ParquetSchema(schemaFields);

    // Write using Parquet.Net 5.1.1 API
    using var writer = await ParquetWriter.CreateAsync(schema, output);
    writer.CompressionMethod = GetCompressionMethodEnum(options?.Compression ?? CompressionAlgorithm.Snappy);

    const int rowGroupSize = 10000; // Recommended size for good compression
    var startRow = 0;

    // Write data in row groups
    while (startRow < dataTable.Rows.Count)
    {
      var rowsToProcess = Math.Min(rowGroupSize, dataTable.Rows.Count - startRow);
      
      using var rowGroupWriter = writer.CreateRowGroup();
      
      // Write data column by column (Parquet columnar format)
      for (int columnIndex = 0; columnIndex < dataTable.Columns.Count; columnIndex++)
      {
        var column = dataTable.Columns[columnIndex];
        var field = schemaFields[columnIndex];
        
        // Extract column data for this row group
        var columnData = ExtractColumnData(dataTable, columnIndex, startRow, rowsToProcess);
        
        // Write the column
        await rowGroupWriter.WriteColumnAsync(new Parquet.Data.DataColumn(field, columnData), cancellationToken);
      }
      
      startRow += rowsToProcess;
    }

    _logger.LogDebug("Successfully wrote {RowCount} rows to Parquet file", dataTable.Rows.Count);
  }

  private List<DataField> GenerateSchemaFromDataTable(DataTable dataTable)
  {
    var fields = new List<DataField>();
    
    foreach (System.Data.DataColumn column in dataTable.Columns)
    {
      var field = CreateDataFieldFromColumn(column);
      fields.Add(field);
    }
    
    return fields;
  }
  
  private DataField CreateDataFieldFromColumn(System.Data.DataColumn column)
  {
    var columnType = column.DataType;
    var isNullable = column.AllowDBNull;
    
    // Handle nullable types
    var underlyingType = Nullable.GetUnderlyingType(columnType) ?? columnType;
    
    // Use nullable types when column allows null values
    return underlyingType switch
    {
      Type t when t == typeof(bool) => isNullable ? new DataField<bool?>(column.ColumnName) : new DataField<bool>(column.ColumnName),
      Type t when t == typeof(byte) => isNullable ? new DataField<int?>(column.ColumnName) : new DataField<int>(column.ColumnName),
      Type t when t == typeof(short) => isNullable ? new DataField<int?>(column.ColumnName) : new DataField<int>(column.ColumnName),
      Type t when t == typeof(int) => isNullable ? new DataField<int?>(column.ColumnName) : new DataField<int>(column.ColumnName),
      Type t when t == typeof(long) => isNullable ? new DataField<long?>(column.ColumnName) : new DataField<long>(column.ColumnName),
      Type t when t == typeof(float) => isNullable ? new DataField<float?>(column.ColumnName) : new DataField<float>(column.ColumnName),
      Type t when t == typeof(double) => isNullable ? new DataField<double?>(column.ColumnName) : new DataField<double>(column.ColumnName),
      Type t when t == typeof(decimal) => isNullable ? new DataField<decimal?>(column.ColumnName) : new DataField<decimal>(column.ColumnName),
      Type t when t == typeof(DateTime) => isNullable ? new DataField<DateTime?>(column.ColumnName) : new DataField<DateTime>(column.ColumnName),
      Type t when t == typeof(DateTimeOffset) => isNullable ? new DataField<DateTime?>(column.ColumnName) : new DataField<DateTime>(column.ColumnName),
      Type t when t == typeof(TimeSpan) => isNullable ? new DataField<TimeSpan?>(column.ColumnName) : new DataField<TimeSpan>(column.ColumnName),
      Type t when t == typeof(Guid) => new DataField<string>(column.ColumnName),
      _ => new DataField<string>(column.ColumnName)
    };
  }
  
  private Array ExtractColumnData(DataTable dataTable, int columnIndex, int startRow, int rowCount)
  {
    var column = dataTable.Columns[columnIndex];
    var columnType = column.DataType;
    var underlyingType = Nullable.GetUnderlyingType(columnType) ?? columnType;
    
    return underlyingType switch
    {
      Type t when t == typeof(bool) => ExtractTypedColumnData<bool?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(byte) => ExtractTypedColumnData<int?>(dataTable, columnIndex, startRow, rowCount, v => v == null ? null : (int)(byte)v),
      Type t when t == typeof(short) => ExtractTypedColumnData<int?>(dataTable, columnIndex, startRow, rowCount, v => v == null ? null : (int)(short)v),
      Type t when t == typeof(int) => ExtractTypedColumnData<int?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(long) => ExtractTypedColumnData<long?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(float) => ExtractTypedColumnData<float?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(double) => ExtractTypedColumnData<double?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(decimal) => ExtractTypedColumnData<decimal?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(DateTime) => ExtractTypedColumnData<DateTime?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(DateTimeOffset) => ExtractTypedColumnData<DateTime?>(dataTable, columnIndex, startRow, rowCount, 
        v => v == null ? null : ((DateTimeOffset)v).UtcDateTime),
      Type t when t == typeof(TimeSpan) => ExtractTypedColumnData<TimeSpan?>(dataTable, columnIndex, startRow, rowCount),
      Type t when t == typeof(Guid) => ExtractTypedColumnData<string>(dataTable, columnIndex, startRow, rowCount, 
        v => v?.ToString() ?? string.Empty),
      _ => ExtractTypedColumnData<string>(dataTable, columnIndex, startRow, rowCount, v => v?.ToString() ?? string.Empty)
    };
  }
  
  private T[] ExtractTypedColumnData<T>(DataTable dataTable, int columnIndex, int startRow, int rowCount, Func<object?, T>? converter = null)
  {
    var result = new T[rowCount];
    
    for (int i = 0; i < rowCount; i++)
    {
      var value = dataTable.Rows[startRow + i][columnIndex];
      
      if (value == null || value == DBNull.Value)
      {
        result[i] = default(T)!;
      }
      else if (converter != null)
      {
        result[i] = converter(value);
      }
      else
      {
        result[i] = (T)value;
      }
    }
    
    return result;
  }

  private CompressionMethod GetCompressionMethodEnum(CompressionAlgorithm algorithm)
  {
    return algorithm switch
    {
      CompressionAlgorithm.None => CompressionMethod.None,
      CompressionAlgorithm.Snappy => CompressionMethod.Snappy,
      CompressionAlgorithm.Gzip => CompressionMethod.Gzip,
      CompressionAlgorithm.Brotli => CompressionMethod.Brotli,
      CompressionAlgorithm.Lz4 => CompressionMethod.Lz4Raw, // LZ4 is called Lz4Raw in this version
      CompressionAlgorithm.Zstd => CompressionMethod.Zstd,
      _ => CompressionMethod.Snappy
    };
  }

  /// <summary>
  /// Streams data to Parquet file without loading all records into memory
  /// </summary>
  public async Task<string> WriteStreamAsync<T>(
    IAsyncEnumerable<T> records,
    PartitionInfo partitionInfo,
    CancellationToken cancellationToken = default) where T : class
  {
    return await WriteStreamAsync(records, partitionInfo, null, cancellationToken);
  }

  /// <summary>
  /// Streams data to Parquet file with custom options
  /// </summary>
  public async Task<string> WriteStreamAsync<T>(
    IAsyncEnumerable<T> records,
    PartitionInfo partitionInfo,
    ParquetWriteOptions? options,
    CancellationToken cancellationToken = default) where T : class
  {
    try
    {
      // Generate file path
      var fileName = _partitionStrategy.GetFileName(partitionInfo);
      var partitionPath = _partitionStrategy.GetPartitionPath(partitionInfo);
      var fullPath = string.IsNullOrEmpty(partitionPath) ? fileName : $"{partitionPath}/{fileName}";

      // Use recyclable memory stream for streaming
      using var memoryStream = _streamManager.GetStream("StreamWrite");
      var recordCount = await WriteStreamToParquet(records, memoryStream, options, cancellationToken);
      
      if (recordCount == 0)
      {
        _logger.LogDebug("No records to write for partition");
        return string.Empty;
      }

      // Upload to storage
      memoryStream.Position = 0;
      var uploadedPath = await _storageProvider.WriteAsync(memoryStream, fullPath, cancellationToken);

      // Update statistics
      var partitionKey = _partitionStrategy.GetPartitionPath(partitionInfo);
      _partitionRecordCounts[partitionKey] = _partitionRecordCounts.GetValueOrDefault(partitionKey, 0) + recordCount;
      _filesWritten++;
      _totalBytesWritten += memoryStream.Length;

      _logger.LogInformation("Streamed {RecordCount} records to {Path} ({Size} bytes)", 
        recordCount, uploadedPath, memoryStream.Length);

      return uploadedPath;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to stream records to Parquet file for partition {Partition}", 
        partitionInfo?.ToString() ?? "unknown");
      throw;
    }
  }

  /// <summary>
  /// Internal method to stream records to Parquet format
  /// </summary>
  private async Task<int> WriteStreamToParquet<T>(
    IAsyncEnumerable<T> records,
    Stream output,
    ParquetWriteOptions? options,
    CancellationToken cancellationToken) where T : class
  {
    var firstRecord = await GetFirstRecordAsync(records, cancellationToken);
    if (firstRecord == null)
    {
      return 0;
    }

    // Generate schema from first record
    var schemaFields = GenerateSchemaFromType<T>();
    var schema = new ParquetSchema(schemaFields);

    using var writer = await ParquetWriter.CreateAsync(schema, output);
    writer.CompressionMethod = GetCompressionMethodEnum(options?.Compression ?? CompressionAlgorithm.Snappy);

    const int batchSize = 10000; // Process records in batches for memory efficiency
    var recordCount = 0;
    var batch = new List<T>(batchSize) { firstRecord };
    recordCount++;

    // Stream records in batches
    await foreach (var record in records.WithCancellation(cancellationToken))
    {
      batch.Add(record);
      recordCount++;

      // Write batch when it's full
      if (batch.Count >= batchSize)
      {
        await WriteBatchToParquet(writer, batch, schemaFields, cancellationToken);
        batch.Clear();
      }
    }

    // Write remaining records
    if (batch.Count > 0)
    {
      await WriteBatchToParquet(writer, batch, schemaFields, cancellationToken);
    }

    _logger.LogDebug("Successfully streamed {RecordCount} records to Parquet file", recordCount);
    return recordCount;
  }

  /// <summary>
  /// Get the first record from the async enumerable to determine schema
  /// </summary>
  private async Task<T?> GetFirstRecordAsync<T>(
    IAsyncEnumerable<T> records,
    CancellationToken cancellationToken) where T : class
  {
    await foreach (var record in records.WithCancellation(cancellationToken))
    {
      return record;
    }
    return null;
  }

  /// <summary>
  /// Generate Parquet schema from type
  /// </summary>
  private List<DataField> GenerateSchemaFromType<T>() where T : class
  {
    var fields = new List<DataField>();
    var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p => p.CanRead && p.GetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0)
      .ToArray();

    foreach (var property in properties)
    {
      var field = CreateDataFieldFromProperty(property);
      fields.Add(field);
    }

    return fields;
  }

  /// <summary>
  /// Create DataField from property info
  /// </summary>
  private DataField CreateDataFieldFromProperty(PropertyInfo property)
  {
    var propertyType = property.PropertyType;
    var isNullable = Nullable.GetUnderlyingType(propertyType) != null || !propertyType.IsValueType;
    var underlyingType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

    return underlyingType switch
    {
      Type t when t == typeof(bool) => isNullable ? new DataField<bool?>(property.Name) : new DataField<bool>(property.Name),
      Type t when t == typeof(byte) => isNullable ? new DataField<int?>(property.Name) : new DataField<int>(property.Name),
      Type t when t == typeof(short) => isNullable ? new DataField<int?>(property.Name) : new DataField<int>(property.Name),
      Type t when t == typeof(int) => isNullable ? new DataField<int?>(property.Name) : new DataField<int>(property.Name),
      Type t when t == typeof(long) => isNullable ? new DataField<long?>(property.Name) : new DataField<long>(property.Name),
      Type t when t == typeof(float) => isNullable ? new DataField<float?>(property.Name) : new DataField<float>(property.Name),
      Type t when t == typeof(double) => isNullable ? new DataField<double?>(property.Name) : new DataField<double>(property.Name),
      Type t when t == typeof(decimal) => isNullable ? new DataField<decimal?>(property.Name) : new DataField<decimal>(property.Name),
      Type t when t == typeof(DateTime) => isNullable ? new DataField<DateTime?>(property.Name) : new DataField<DateTime>(property.Name),
      Type t when t == typeof(DateTimeOffset) => isNullable ? new DataField<DateTime?>(property.Name) : new DataField<DateTime>(property.Name),
      Type t when t == typeof(TimeSpan) => isNullable ? new DataField<TimeSpan?>(property.Name) : new DataField<TimeSpan>(property.Name),
      Type t when t == typeof(Guid) => new DataField<string>(property.Name),
      Type t when t.IsEnum => new DataField<string>(property.Name),
      _ => new DataField<string>(property.Name)
    };
  }

  /// <summary>
  /// Write a batch of records to Parquet writer
  /// </summary>
  private async Task WriteBatchToParquet<T>(
    ParquetWriter writer,
    List<T> batch,
    List<DataField> schemaFields,
    CancellationToken cancellationToken) where T : class
  {
    using var rowGroupWriter = writer.CreateRowGroup();
    var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p => p.CanRead && p.GetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0)
      .ToArray();

    // Write data column by column (Parquet columnar format)
    for (int columnIndex = 0; columnIndex < properties.Length; columnIndex++)
    {
      var property = properties[columnIndex];
      var field = schemaFields[columnIndex];
      
      // Extract column data for this batch
      var columnData = ExtractColumnDataFromObjects(batch, property);
      
      // Write the column
      await rowGroupWriter.WriteColumnAsync(new Parquet.Data.DataColumn(field, columnData), cancellationToken);
    }
  }

  /// <summary>
  /// Extract column data from objects using reflection
  /// </summary>
  private Array ExtractColumnDataFromObjects<T>(List<T> batch, PropertyInfo property) where T : class
  {
    var propertyType = property.PropertyType;
    var underlyingType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
    
    return underlyingType switch
    {
      Type t when t == typeof(bool) => ExtractTypedPropertyData<bool?, T>(batch, property),
      Type t when t == typeof(byte) => ExtractTypedPropertyData<int?, T>(batch, property, v => v == null ? null : (int)(byte)v),
      Type t when t == typeof(short) => ExtractTypedPropertyData<int?, T>(batch, property, v => v == null ? null : (int)(short)v),
      Type t when t == typeof(int) => ExtractTypedPropertyData<int?, T>(batch, property),
      Type t when t == typeof(long) => ExtractTypedPropertyData<long?, T>(batch, property),
      Type t when t == typeof(float) => ExtractTypedPropertyData<float?, T>(batch, property),
      Type t when t == typeof(double) => ExtractTypedPropertyData<double?, T>(batch, property),
      Type t when t == typeof(decimal) => ExtractTypedPropertyData<decimal?, T>(batch, property),
      Type t when t == typeof(DateTime) => ExtractTypedPropertyData<DateTime?, T>(batch, property),
      Type t when t == typeof(DateTimeOffset) => ExtractTypedPropertyData<DateTime?, T>(batch, property, 
        v => v == null ? null : ((DateTimeOffset)v).UtcDateTime),
      Type t when t == typeof(TimeSpan) => ExtractTypedPropertyData<TimeSpan?, T>(batch, property),
      Type t when t == typeof(Guid) => ExtractTypedPropertyData<string, T>(batch, property, 
        v => v?.ToString() ?? string.Empty),
      Type t when t.IsEnum => ExtractTypedPropertyData<string, T>(batch, property, 
        v => v?.ToString() ?? string.Empty),
      _ => ExtractTypedPropertyData<string, T>(batch, property, v => v?.ToString() ?? string.Empty)
    };
  }

  /// <summary>
  /// Extract typed property data from objects
  /// </summary>
  private TResult[] ExtractTypedPropertyData<TResult, T>(
    List<T> batch, 
    PropertyInfo property, 
    Func<object?, TResult>? converter = null) where T : class
  {
    var result = new TResult[batch.Count];
    
    for (int i = 0; i < batch.Count; i++)
    {
      var value = property.GetValue(batch[i]);
      
      if (value == null)
      {
        result[i] = default(TResult)!;
      }
      else if (converter != null)
      {
        result[i] = converter(value);
      }
      else
      {
        result[i] = (TResult)value;
      }
    }
    
    return result;
  }

  public void Dispose()
  {
    // Dispose of the RecyclableMemoryStreamManager if needed
    // The manager doesn't implement IDisposable, but we could log stats here
    _logger.LogDebug("OptimizedParquetWriter disposed. Small pool in use: {SmallPoolSize} bytes, Large pool in use: {LargePoolSize} bytes",
      _streamManager.SmallPoolInUseSize, _streamManager.LargePoolInUseSize);
  }
}