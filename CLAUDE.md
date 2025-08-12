# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

This repository contains the **Critter.Analytics** library - a drop-in analytics export library for Wolverine/Marten applications that automatically exports event-sourced data to Parquet files for analytics and data science use cases.

## Current State

The project has completed **Prompt 1** - Core Infrastructure and Domain Models. The codebase contains:

- **Product Requirements Document** (`docs/analytics-export-prd.md`) - Complete technical specification
- **Implementation Prompts** (`docs/prompts.md`) - 14 detailed implementation prompts for building the library
- **Core Infrastructure** - Foundational domain models and interfaces implemented

### Completed Components

#### Domain Models (`src/Core/Models/`)
- `ExportType` - Enum for Full/Incremental export types
- `ExportCheckpoint` - Tracks export state for resumability with equality/comparison support
- `BufferedEvent` - Wrapper for real-time events with metadata
- `ComponentExportResult` - Results from individual export operations
- `ExportResult` - Overall export results with aggregation from multiple components

#### Core Interfaces (`src/Core/Abstractions/`)
- `IExportStateTracker` - Export checkpoint persistence
- `IEventBuffer` - Memory-efficient event buffering
- `IStorageProvider` - Cloud storage abstraction
- `IEventStreamExporter` - Event stream export operations  
- `IAggregateExporter` - Aggregate snapshot exports
- `ITimeSeriesExporter` - Time-series metrics exports

#### Test Infrastructure

- **Unit Tests** - Comprehensive test coverage for all models with JSON serialization using xUnit assertions
- **Mock Implementations** - Complete mock implementations for all interfaces
- **Test Framework** - xUnit and NSubstitute configured (MIT licensed testing stack)

## Architecture Overview

The planned library will provide:

- **Zero-friction integration** with single-line setup
- **Flexible scheduling** using Wolverine's native scheduling for full vs incremental exports  
- **Real-time streaming** with micro-batching and non-blocking event capture
- **Performance optimization** including write amplification mitigation and intelligent buffering
- **Cloud storage support** for S3, Azure Blob Storage, and Google Cloud Storage

### Core Components (Planned)

1. **Event Interceptor** - Captures events in real-time without blocking
2. **Scheduled Exports** - Wolverine-based scheduling for full/incremental exports
3. **Real-time Buffer** - Memory-efficient buffering with automatic flushing
4. **Export Services** - Generic exporters for events, aggregates, and time-series
5. **Storage Abstraction** - Pluggable storage providers

## Implementation Plan

The library will be implemented following 14 structured prompts in this order:

1. **Core Infrastructure** (Prompts 1-2) - Domain models and configuration system
2. **Storage Layer** (Prompts 3-6) - Storage providers, buffering, state tracking, Parquet writing
3. **Export Logic** (Prompts 7, 11) - Event stream and aggregate exporters  
4. **Integration Layer** (Prompts 8-10) - Wolverine scheduling, real-time service, Marten interceptor
5. **Operations** (Prompts 12-14) - Monitoring, service registration, testing

## Technology Stack

- **.NET 9.0** - Target framework
- **Wolverine** - Message handling and scheduling
- **Marten** - Event store and document database  
- **Parquet.NET** - Columnar file format
- **System.Threading.Channels** - Memory-efficient buffering
- **AWS SDK** - S3 storage provider
- **xUnit, NSubstitute** - Testing (using MIT licensed components only)

## Development Commands

Core infrastructure is implemented with the following commands available:

- `dotnet build` - Build the solution
- `dotnet test` - Run all tests (currently 43 passing tests)
- `dotnet test tests/Critter.Analytics.UnitTests` - Run unit tests only
- `dotnet pack` - Create NuGet packages (when ready for distribution)

## Project Structure

```
Critter.Analytics/
├── src/Core/                          # Core library implementation
│   ├── Models/                        # Domain models
│   │   ├── ExportType.cs             # Export type enumeration
│   │   ├── ExportCheckpoint.cs       # Export state tracking
│   │   ├── BufferedEvent.cs          # Event buffer wrapper
│   │   ├── ComponentExportResult.cs  # Individual export results
│   │   └── ExportResult.cs           # Overall export results
│   └── Abstractions/                 # Core interfaces
│       ├── IExportStateTracker.cs    # State persistence interface
│       ├── IEventBuffer.cs           # Event buffering interface
│       ├── IStorageProvider.cs       # Storage abstraction
│       ├── IEventStreamExporter.cs   # Event export interface
│       ├── IAggregateExporter.cs     # Aggregate export interface
│       └── ITimeSeriesExporter.cs    # Time-series export interface
├── tests/
│   ├── Critter.Analytics.UnitTests/      # Unit test suite
│   │   ├── Models/                               # Model tests
│   │   └── Mocks/                               # Mock implementations
│   └── Critter.Analytics.IntegrationTests/  # Integration tests
├── docs/                             # Documentation
│   ├── analytics-export-prd.md      # Product requirements
│   └── prompts.md                    # Implementation prompts
└── Critter.Analytics.sln     # Solution file
```

## Key Design Principles

- **Performance first** - Optimized for high throughput with minimal overhead
- **Non-blocking** - Real-time capture doesn't impact application performance
- **Resilient** - Circuit breakers, retries, and graceful degradation
- **Observable** - Comprehensive metrics and health checks
- **Extensible** - Pluggable storage providers and custom exporters



## Development Guidelines

### Naming Conventions
- Use Conventional Commits for messages (feat:, fix:, docs:, etc.)
- Branch names: ticket-number format (e.g., EAT-379)
- Commands: `{Action}{Target}Command` (e.g., `RecordTouchpointCommand`)
- Events: Past tense `{Target}{Action}Event` (e.g., `TouchpointRecordedEvent`)
- Queries: `Get{Target}Query` or `List{Target}Query`

### Code Organization
- Keep domain logic in aggregates
- Handlers should be thin, delegating to aggregates
- Use projections for read models
- Middleware for cross-cutting concerns

### Testing Requirements
- Aim for 70%+ unit test coverage
- Test handlers, aggregates, and projections
- Use integration tests for API endpoints
- Mock external dependencies
- Never mock linq statements or IQueryable.  it is too complex
- Implement integration tests for IQueryable and linq using actual marten postgres db.


## Rules

- Always check the @docs/analytics-export-prd.md when planning your work, and between every step to make sure you're implementing the right thing.   If in doubt the PRD wins.
- If the PRD is wrong ask me if I would like you to change it.
- Always check your work.
- Use 3rd party open source libraries.
- Do not write custom code or code from scratch if a library exists that could do the work instead.
- When tests fail, determine if the test broke or the code is wrong.
- Do not comment out code to fix problems.
- Always fully implement every feature.
- Never leave "TODO"s unimplemented.  
- Never use NotImplementedExceptions.
- Handle Errors cleanly, avoid throwing unnecessary exceptions.
- When catching exceptions, always log the exception.
- Treat warnings as errors.

## Code Styles

- Indents should us two spaces.
- Files and Folders should follow DotNet style guide.
- Avoid nested if and lengthy if-else statements.

## Log Levels

- Error: should be reserved for only critical failures that require human intervention.
- Warn: Most problems should be warnings, if we see a lot of warnings in the observability platform, then it requires human intervention.

