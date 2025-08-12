# Build stage
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Copy solution file
COPY ../WolverineMarten.Analytics.sln ./

# Copy project files
COPY ../src/Core/*.csproj ./src/Core/
COPY ../src/Wolverine/*.csproj ./src/Wolverine/
COPY ../src/Marten/*.csproj ./src/Marten/
COPY SampleApp/*.csproj ./samples/SampleApp/

# Restore dependencies
RUN dotnet restore ./samples/SampleApp/SampleApp.csproj

# Copy all source code
COPY ../src/ ./src/
COPY SampleApp/ ./samples/SampleApp/

# Build the application
WORKDIR /src/samples/SampleApp
RUN dotnet build -c Release -o /app/build

# Publish the application
RUN dotnet publish -c Release -o /app/publish

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

# Install curl for health checks
RUN apt-get update && apt-get install -y curl && apt-get clean && rm -rf /var/lib/apt/lists/*

# Copy published application
COPY --from=build /app/publish .

# Create directories for file exports
RUN mkdir -p /app/analytics-exports && \
    mkdir -p /app/logs && \
    chmod 755 /app/analytics-exports /app/logs

# Set environment variables
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

# Expose port
EXPOSE 8080

# Health check
HEALTHCHECK --interval=30s --timeout=10s --start-period=30s --retries=3 \
    CMD curl -f http://localhost:8080/health || exit 1

# Run the application
ENTRYPOINT ["dotnet", "SampleApp.dll"]