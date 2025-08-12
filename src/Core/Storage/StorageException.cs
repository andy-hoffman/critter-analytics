using System;

namespace Critter.Analytics.Core.Storage
{
  public class StorageException : Exception
  {
    public string? StorageProvider { get; }
    public string? Path { get; }
    public string? Operation { get; }

    public StorageException(string message) : base(message)
    {
    }

    public StorageException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public StorageException(string message, string storageProvider, string path, string operation) : base(message)
    {
      StorageProvider = storageProvider;
      Path = path;
      Operation = operation;
    }

    public StorageException(string message, string storageProvider, string path, string operation, Exception innerException) 
      : base(message, innerException)
    {
      StorageProvider = storageProvider;
      Path = path;
      Operation = operation;
    }

    public override string ToString()
    {
      var baseString = base.ToString();
      var details = new System.Text.StringBuilder();
      
      if (!string.IsNullOrEmpty(StorageProvider))
        details.Append($" [Provider: {StorageProvider}]");
      
      if (!string.IsNullOrEmpty(Path))
        details.Append($" [Path: {Path}]");
      
      if (!string.IsNullOrEmpty(Operation))
        details.Append($" [Operation: {Operation}]");
      
      if (details.Length > 0)
      {
        // Insert the details after the exception type and message, before the stack trace
        var messageEnd = baseString.IndexOf(" ---> ");
        if (messageEnd == -1)
        {
          var stackTraceStart = baseString.IndexOf("   at ");
          if (stackTraceStart > 0)
          {
            return baseString.Substring(0, stackTraceStart) + details.ToString() + "\r\n" + baseString.Substring(stackTraceStart);
          }
        }
      }
      
      return baseString + details.ToString();
    }
  }
}