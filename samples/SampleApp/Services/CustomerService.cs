using Marten;
using SampleApp.Domain;

namespace SampleApp.Services;

/// <summary>
/// Business logic service for customer operations
/// Demonstrates how the analytics library captures events from business operations
/// </summary>
public class CustomerService
{
    private readonly IDocumentStore _documentStore;
    private readonly ILogger<CustomerService> _logger;

    public CustomerService(IDocumentStore documentStore, ILogger<CustomerService> logger)
    {
        _documentStore = documentStore;
        _logger = logger;
    }

    /// <summary>
    /// Register a new customer
    /// </summary>
    public async Task<RegisterCustomerResult> RegisterCustomerAsync(RegisterCustomerRequest request)
    {
        try
        {
            await using var session = _documentStore.LightweightSession();

            // Check if email already exists
            var existingCustomer = await session.Query<Customer>()
                .FirstOrDefaultAsync(c => c.Email == request.Email);

            if (existingCustomer != null)
            {
                return new RegisterCustomerResult
                {
                    Success = false,
                    ErrorMessage = "Email address is already registered"
                };
            }

            // Create customer aggregate
            var customer = Customer.Create(
                Guid.NewGuid(),
                request.FirstName,
                request.LastName,
                request.Email,
                request.Phone,
                request.Address);

            // Store customer document and start event stream
            session.Store(customer);
            session.Events.StartStream<Customer>(customer.Id, new CustomerRegistered
            {
                CustomerId = customer.Id,
                FirstName = customer.FirstName,
                LastName = customer.LastName,
                Email = customer.Email,
                Phone = customer.Phone,
                Address = customer.Address,
                RegisteredAt = customer.RegisteredAt
            });

            await session.SaveChangesAsync();

            _logger.LogInformation("Customer {CustomerId} registered: {Email}", 
                customer.Id, customer.Email);

            return new RegisterCustomerResult
            {
                Success = true,
                CustomerId = customer.Id
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error registering customer with email {Email}", request.Email);
            return new RegisterCustomerResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Update customer profile
    /// </summary>
    public async Task<UpdateCustomerResult> UpdateCustomerAsync(Guid customerId, UpdateCustomerRequest request)
    {
        try
        {
            await using var session = _documentStore.LightweightSession();

            var customer = await session.LoadAsync<Customer>(customerId);
            if (customer == null)
            {
                return new UpdateCustomerResult
                {
                    Success = false,
                    ErrorMessage = "Customer not found"
                };
            }

            // Update customer using business logic
            customer.UpdateProfile(request.FirstName, request.LastName, request.Phone, request.Address);

            // Store updated customer and append event
            session.Store(customer);
            session.Events.Append(customerId, new CustomerProfileUpdated
            {
                CustomerId = customerId,
                FirstName = request.FirstName,
                LastName = request.LastName,
                Phone = request.Phone,
                Address = request.Address,
                UpdatedAt = DateTime.UtcNow
            });

            await session.SaveChangesAsync();

            _logger.LogInformation("Customer {CustomerId} profile updated", customerId);

            return new UpdateCustomerResult
            {
                Success = true
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating customer {CustomerId}", customerId);
            return new UpdateCustomerResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Get customer details
    /// </summary>
    public async Task<CustomerDetails?> GetCustomerAsync(Guid customerId)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            var customer = await session.LoadAsync<Customer>(customerId);
            if (customer == null)
            {
                return null;
            }

            // Get customer summary from projection for additional stats
            var customerSummary = await session.LoadAsync<CustomerSummary>(customerId);

            return new CustomerDetails
            {
                Id = customer.Id,
                FirstName = customer.FirstName,
                LastName = customer.LastName,
                Email = customer.Email,
                Phone = customer.Phone,
                Address = customer.Address,
                RegisteredAt = customer.RegisteredAt,
                Status = customer.Status.ToString(),
                TotalOrderValue = customerSummary?.TotalOrderValue ?? customer.TotalOrderValue,
                TotalOrderCount = customerSummary?.TotalOrderCount ?? customer.TotalOrderCount,
                LastOrderDate = customerSummary?.LastOrderDate,
                LastModified = customer.LastModified
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving customer {CustomerId}", customerId);
            return null;
        }
    }

    /// <summary>
    /// Search customers
    /// </summary>
    public async Task<List<CustomerSummary>> SearchCustomersAsync(CustomerSearchRequest request)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            var query = session.Query<Customer>().AsQueryable();

            // Apply filters
            if (!string.IsNullOrEmpty(request.EmailFilter))
            {
                query = query.Where(c => c.Email.Contains(request.EmailFilter));
            }

            if (!string.IsNullOrEmpty(request.NameFilter))
            {
                query = query.Where(c => 
                    c.FirstName.Contains(request.NameFilter) || 
                    c.LastName.Contains(request.NameFilter));
            }

            if (request.RegisteredAfter.HasValue)
            {
                query = query.Where(c => c.RegisteredAt >= request.RegisteredAfter.Value);
            }

            if (request.RegisteredBefore.HasValue)
            {
                query = query.Where(c => c.RegisteredAt <= request.RegisteredBefore.Value);
            }

            var customers = await query
                .OrderBy(c => c.LastName)
                .ThenBy(c => c.FirstName)
                .Skip(request.Skip)
                .Take(Math.Min(request.Take, 100)) // Limit max results
                .ToListAsync();

            // Convert to summary format
            return customers.Select(c => new CustomerSummary
            {
                Id = c.Id,
                FirstName = c.FirstName,
                LastName = c.LastName,
                Email = c.Email,
                Phone = c.Phone,
                RegisteredAt = c.RegisteredAt,
                Status = c.Status.ToString(),
                TotalOrderValue = c.TotalOrderValue,
                TotalOrderCount = c.TotalOrderCount,
                LastModified = c.LastModified
            }).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error searching customers");
            return new List<CustomerSummary>();
        }
    }

    /// <summary>
    /// Get customer statistics
    /// </summary>
    public async Task<CustomerStatistics> GetCustomerStatisticsAsync(DateTime? fromDate = null, DateTime? toDate = null)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            fromDate ??= DateTime.UtcNow.AddDays(-30);
            toDate ??= DateTime.UtcNow;

            var newCustomers = await session.Query<Customer>()
                .Where(c => c.RegisteredAt >= fromDate && c.RegisteredAt <= toDate)
                .ToListAsync();

            var allCustomers = await session.Query<Customer>().ToListAsync();

            var activeCustomers = await session.Query<Customer>()
                .Where(c => c.Status == CustomerStatus.Active)
                .CountAsync();

            return new CustomerStatistics
            {
                FromDate = fromDate.Value,
                ToDate = toDate.Value,
                TotalCustomers = allCustomers.Count,
                NewCustomers = newCustomers.Count,
                ActiveCustomers = activeCustomers,
                AverageOrdersPerCustomer = allCustomers.Any() ? allCustomers.Average(c => c.TotalOrderCount) : 0,
                AverageRevenuePerCustomer = allCustomers.Any() ? allCustomers.Average(c => c.TotalOrderValue) : 0,
                TopCustomersByRevenue = allCustomers
                    .OrderByDescending(c => c.TotalOrderValue)
                    .Take(10)
                    .Select(c => new TopCustomer
                    {
                        Id = c.Id,
                        Name = $"{c.FirstName} {c.LastName}",
                        Email = c.Email,
                        TotalOrderValue = c.TotalOrderValue,
                        TotalOrderCount = c.TotalOrderCount
                    })
                    .ToList()
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating customer statistics for period {FromDate} to {ToDate}", fromDate, toDate);
            throw;
        }
    }

    /// <summary>
    /// Get customer activity timeline
    /// </summary>
    public async Task<List<CustomerActivityItem>> GetCustomerActivityAsync(Guid customerId, int take = 50)
    {
        try
        {
            await using var session = _documentStore.QuerySession();

            // Get events for this customer from different streams
            var customerEvents = await session.Events
                .QueryAllRawEvents()
                .Where(e => e.StreamId == customerId)
                .OrderByDescending(e => e.Timestamp)
                .Take(take)
                .ToListAsync();

            var activities = new List<CustomerActivityItem>();

            foreach (var evt in customerEvents)
            {
                var activity = evt.EventTypeName switch
                {
                    nameof(CustomerRegistered) => new CustomerActivityItem
                    {
                        Timestamp = evt.Timestamp.DateTime,
                        ActivityType = "Registration",
                        Description = "Customer registered",
                        EventData = evt.Data
                    },
                    nameof(CustomerProfileUpdated) => new CustomerActivityItem
                    {
                        Timestamp = evt.Timestamp.DateTime,
                        ActivityType = "Profile Update",
                        Description = "Customer profile updated",
                        EventData = evt.Data
                    },
                    nameof(OrderPlaced) => new CustomerActivityItem
                    {
                        Timestamp = evt.Timestamp.DateTime,
                        ActivityType = "Order Placed",
                        Description = "New order placed",
                        EventData = evt.Data
                    },
                    _ => new CustomerActivityItem
                    {
                        Timestamp = evt.Timestamp.DateTime,
                        ActivityType = evt.EventTypeName,
                        Description = $"Event: {evt.EventTypeName}",
                        EventData = evt.Data
                    }
                };

                activities.Add(activity);
            }

            return activities;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving customer activity for {CustomerId}", customerId);
            return new List<CustomerActivityItem>();
        }
    }
}

// Data Transfer Objects

public class RegisterCustomerRequest
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public Address Address { get; set; } = new();
}

public class RegisterCustomerResult
{
    public bool Success { get; set; }
    public Guid? CustomerId { get; set; }
    public string? ErrorMessage { get; set; }
}

public class UpdateCustomerRequest
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public Address Address { get; set; } = new();
}

public class UpdateCustomerResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
}

public class CustomerDetails
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public Address Address { get; set; } = new();
    public DateTime RegisteredAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal TotalOrderValue { get; set; }
    public int TotalOrderCount { get; set; }
    public DateTime? LastOrderDate { get; set; }
    public DateTime LastModified { get; set; }
}

public class CustomerSearchRequest
{
    public string? EmailFilter { get; set; }
    public string? NameFilter { get; set; }
    public DateTime? RegisteredAfter { get; set; }
    public DateTime? RegisteredBefore { get; set; }
    public int Skip { get; set; } = 0;
    public int Take { get; set; } = 50;
}

public class CustomerStatistics
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int TotalCustomers { get; set; }
    public int NewCustomers { get; set; }
    public int ActiveCustomers { get; set; }
    public double AverageOrdersPerCustomer { get; set; }
    public decimal AverageRevenuePerCustomer { get; set; }
    public List<TopCustomer> TopCustomersByRevenue { get; set; } = new();
}

public class TopCustomer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public decimal TotalOrderValue { get; set; }
    public int TotalOrderCount { get; set; }
}

public class CustomerActivityItem
{
    public DateTime Timestamp { get; set; }
    public string ActivityType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public object? EventData { get; set; }
}