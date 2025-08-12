using Bogus;
using Marten;
using SampleApp.Domain;

namespace SampleApp.Services;

/// <summary>
/// Service to generate realistic sample data for testing the analytics library
/// Uses Bogus library to create realistic fake data
/// </summary>
public class SampleDataGenerator
{
    private readonly IDocumentStore _documentStore;
    private readonly ILogger<SampleDataGenerator> _logger;
    
    private readonly Faker<Customer> _customerFaker;
    private readonly Faker<OrderItem> _orderItemFaker;
    private readonly List<string> _products;

    public SampleDataGenerator(IDocumentStore documentStore, ILogger<SampleDataGenerator> logger)
    {
        _documentStore = documentStore;
        _logger = logger;
        
        // Set up realistic product catalog
        _products = GenerateProducts();
        
        // Configure Bogus fakers
        _customerFaker = new Faker<Customer>()
            .RuleFor(c => c.Id, f => Guid.NewGuid())
            .RuleFor(c => c.FirstName, f => f.Name.FirstName())
            .RuleFor(c => c.LastName, f => f.Name.LastName())
            .RuleFor(c => c.Email, (f, c) => f.Internet.Email(c.FirstName, c.LastName))
            .RuleFor(c => c.Phone, f => f.Phone.PhoneNumber())
            .RuleFor(c => c.RegisteredAt, f => f.Date.Between(DateTime.Now.AddYears(-2), DateTime.Now.AddDays(-1)))
            .RuleFor(c => c.Address, f => new Address
            {
                Street = f.Address.StreetAddress(),
                City = f.Address.City(),
                State = f.Address.StateAbbr(),
                ZipCode = f.Address.ZipCode(),
                Country = "USA"
            });

        _orderItemFaker = new Faker<OrderItem>()
            .RuleFor(i => i.ProductId, f => f.PickRandom(_products))
            .RuleFor(i => i.ProductName, (f, i) => GetProductName(i.ProductId))
            .RuleFor(i => i.Quantity, f => f.Random.Int(1, 5))
            .RuleFor(i => i.Price, f => f.Random.Decimal(5, 500));
    }

    /// <summary>
    /// Generate a comprehensive dataset for testing
    /// </summary>
    public async Task<DataGenerationResult> GenerateDatasetAsync(DataGenerationOptions options)
    {
        var result = new DataGenerationResult();
        var faker = new Faker();
        
        _logger.LogInformation("Starting data generation with {CustomerCount} customers and {OrderCount} orders", 
            options.CustomerCount, options.OrderCount);

        await using var session = _documentStore.LightweightSession();

        // Generate customers
        var customers = new List<Customer>();
        for (int i = 0; i < options.CustomerCount; i++)
        {
            var customer = GenerateCustomer();
            customers.Add(customer);
            
            // Store as aggregate for analytics export
            session.Store(customer);
            
            // Also create the registration event
            session.Events.StartStream<Customer>(customer.Id, 
                new CustomerRegistered
                {
                    CustomerId = customer.Id,
                    FirstName = customer.FirstName,
                    LastName = customer.LastName,
                    Email = customer.Email,
                    Phone = customer.Phone,
                    Address = customer.Address,
                    RegisteredAt = customer.RegisteredAt
                });
        }

        await session.SaveChangesAsync();
        result.CustomersCreated = customers.Count;
        _logger.LogInformation("Created {Count} customers", customers.Count);

        // Generate orders with realistic patterns
        var startDate = DateTime.Now.AddDays(-options.DaysOfHistory);
        var endDate = DateTime.Now;
        
        for (int i = 0; i < options.OrderCount; i++)
        {
            var customer = faker.PickRandom(customers);
            var orderDate = faker.Date.Between(startDate, endDate);
            
            // Create order with realistic patterns
            var order = GenerateOrderForCustomer(customer.Id, orderDate, options);
            
            // Store the order events
            var streamId = order.Id;
            session.Events.StartStream<Order>(streamId, CreateOrderEvents(order, orderDate));

            result.OrdersCreated++;
            
            // Periodically save to avoid large transactions
            if (i % 100 == 0)
            {
                await session.SaveChangesAsync();
                _logger.LogDebug("Saved batch {BatchNumber} of orders", i / 100 + 1);
            }
        }

        await session.SaveChangesAsync();
        
        // Generate additional realistic events
        if (options.IncludeUserActivity)
        {
            await GenerateUserActivityEvents(session, customers, options);
            result.ActivityEventsCreated = options.OrderCount * 3; // Approximate
        }

        if (options.IncludePaymentEvents)
        {
            await GeneratePaymentEvents(session, result.OrdersCreated, options);
            result.PaymentEventsCreated = result.OrdersCreated;
        }

        await session.SaveChangesAsync();
        
        result.CompletedAt = DateTime.UtcNow;
        
        _logger.LogInformation("Data generation completed: {CustomersCreated} customers, {OrdersCreated} orders, " +
            "{ActivityEvents} activity events, {PaymentEvents} payment events",
            result.CustomersCreated, result.OrdersCreated, result.ActivityEventsCreated, result.PaymentEventsCreated);

        return result;
    }

    /// <summary>
    /// Generate orders continuously for real-time testing
    /// </summary>
    public async Task StartContinuousOrderGeneration(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting continuous order generation");

        // Get existing customers or create some
        await using var session = _documentStore.QuerySession();
        var customersReadOnly = await session.Query<Customer>().Take(100).ToListAsync(cancellationToken);
        var customers = customersReadOnly.ToList();
        
        if (!customers.Any())
        {
            _logger.LogWarning("No customers found for continuous generation. Creating some...");
            var result = await GenerateDatasetAsync(new DataGenerationOptions { CustomerCount = 50, OrderCount = 0 });
            var customersAfterGeneration = await session.Query<Customer>().Take(50).ToListAsync(cancellationToken);
            customers = customersAfterGeneration.ToList();
        }

        var faker = new Faker();
        var orderInterval = TimeSpan.FromSeconds(faker.Random.Double(5, 30));

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var writeSession = _documentStore.LightweightSession();
                
                var customer = faker.PickRandom(customers);
                var order = GenerateOrderForCustomer(customer.Id, DateTime.UtcNow, 
                    new DataGenerationOptions { OrderComplexity = OrderComplexity.Simple });

                // Create order events
                var events = CreateOrderEvents(order, DateTime.UtcNow);
                writeSession.Events.StartStream<Order>(order.Id, events);
                
                await writeSession.SaveChangesAsync(cancellationToken);
                
                _logger.LogDebug("Generated continuous order {OrderId} for customer {CustomerId}", 
                    order.Id, customer.Id);

                // Random delay between orders
                orderInterval = TimeSpan.FromSeconds(faker.Random.Double(5, 30));
                await Task.Delay(orderInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during continuous order generation");
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
        }

        _logger.LogInformation("Continuous order generation stopped");
    }

    private Customer GenerateCustomer()
    {
        return _customerFaker.Generate();
    }

    private Order GenerateOrderForCustomer(Guid customerId, DateTime orderDate, DataGenerationOptions options)
    {
        var faker = new Faker();
        
        // Generate order items based on complexity
        var itemCount = options.OrderComplexity switch
        {
            OrderComplexity.Simple => faker.Random.Int(1, 3),
            OrderComplexity.Medium => faker.Random.Int(2, 7),
            OrderComplexity.Complex => faker.Random.Int(5, 15),
            _ => faker.Random.Int(1, 5)
        };

        var items = _orderItemFaker.Generate(itemCount);
        
        var order = new Order
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            Items = items,
            TotalAmount = items.Sum(i => i.Price * i.Quantity),
            PlacedAt = orderDate,
            ShippingAddress = faker.Address.FullAddress(),
            Status = OrderStatus.Pending,
            LastModified = orderDate
        };

        // Simulate order progression over time
        var progressRandom = faker.Random.Double();
        if (progressRandom > 0.7 && orderDate < DateTime.Now.AddDays(-1)) // 30% shipped
        {
            order.Status = OrderStatus.Shipped;
            order.ShippedAt = orderDate.AddDays(faker.Random.Double(1, 5));
            order.TrackingNumber = $"TRK{faker.Random.Int(1000000, 9999999)}";
            
            if (progressRandom > 0.85 && order.ShippedAt < DateTime.Now.AddDays(-2)) // 15% completed
            {
                order.Status = OrderStatus.Completed;
                order.CompletedAt = order.ShippedAt.Value.AddDays(faker.Random.Double(1, 7));
            }
        }
        else if (progressRandom < 0.05) // 5% cancelled
        {
            order.Status = OrderStatus.Cancelled;
        }

        return order;
    }

    private List<object> CreateOrderEvents(Order order, DateTime baseTime)
    {
        var events = new List<object>();
        
        // Always start with OrderPlaced
        events.Add(new OrderPlaced
        {
            OrderId = order.Id,
            CustomerId = order.CustomerId,
            Items = order.Items,
            TotalAmount = order.TotalAmount,
            PlacedAt = baseTime,
            ShippingAddress = order.ShippingAddress ?? ""
        });

        // Add subsequent events based on order status
        if (order.Status == OrderStatus.Shipped && order.ShippedAt.HasValue)
        {
            events.Add(new OrderShipped
            {
                OrderId = order.Id,
                TrackingNumber = order.TrackingNumber ?? "",
                ShippedAt = order.ShippedAt.Value
            });
        }

        if (order.Status == OrderStatus.Completed && order.CompletedAt.HasValue)
        {
            events.Add(new OrderCompleted
            {
                OrderId = order.Id,
                CompletedAt = order.CompletedAt.Value
            });
        }

        if (order.Status == OrderStatus.Cancelled)
        {
            events.Add(new OrderCancelled
            {
                OrderId = order.Id,
                Reason = "Customer requested cancellation",
                CancelledAt = baseTime.AddMinutes(30) // Cancelled shortly after placement
            });
        }

        return events;
    }

    private Task GenerateUserActivityEvents(IDocumentSession session, List<Customer> customers, DataGenerationOptions options)
    {
        var faker = new Faker();
        
        foreach (var customer in customers.Take(Math.Min(customers.Count, 100))) // Limit for performance
        {
            var sessionId = Guid.NewGuid();
            var sessionStart = faker.Date.Between(DateTime.Now.AddDays(-30), DateTime.Now);
            
            // User session started
            session.Events.Append(sessionId, new UserSessionStarted
            {
                SessionId = sessionId,
                CustomerId = customer.Id,
                IpAddress = faker.Internet.Ip(),
                UserAgent = faker.Internet.UserAgent(),
                StartedAt = sessionStart
            });

            // Product views
            var viewCount = faker.Random.Int(1, 10);
            for (int i = 0; i < viewCount; i++)
            {
                session.Events.Append(sessionId, new ProductViewed
                {
                    SessionId = sessionId,
                    CustomerId = customer.Id,
                    ProductId = faker.PickRandom(_products),
                    ViewedAt = sessionStart.AddMinutes(i * 2)
                });
            }

            // Maybe add to cart
            if (faker.Random.Bool(0.3f)) // 30% add to cart
            {
                session.Events.Append(sessionId, new CartItemAdded
                {
                    SessionId = sessionId,
                    CustomerId = customer.Id,
                    ProductId = faker.PickRandom(_products),
                    Quantity = faker.Random.Int(1, 3),
                    AddedAt = sessionStart.AddMinutes(viewCount * 2)
                });
            }

            // Session ended
            var duration = TimeSpan.FromMinutes(faker.Random.Double(5, 120));
            session.Events.Append(sessionId, new UserSessionEnded
            {
                SessionId = sessionId,
                Duration = duration,
                PageViews = viewCount + 2,
                EndedAt = sessionStart.Add(duration)
            });
        }
        
        return Task.CompletedTask;
    }

    private Task GeneratePaymentEvents(IDocumentSession session, int orderCount, DataGenerationOptions options)
    {
        var faker = new Faker();
        
        // This is a simplified approach - in reality you'd correlate with actual orders
        for (int i = 0; i < orderCount; i++)
        {
            var orderId = Guid.NewGuid(); // In reality, use actual order IDs
            var amount = faker.Random.Decimal(10, 1000);
            var processedAt = faker.Date.Between(DateTime.Now.AddDays(-30), DateTime.Now);
            
            if (faker.Random.Bool(0.95f)) // 95% successful payments
            {
                session.Events.Append(orderId, new PaymentProcessed
                {
                    OrderId = orderId,
                    PaymentId = Guid.NewGuid(),
                    Amount = amount,
                    PaymentMethod = faker.PickRandom("Credit Card", "PayPal", "Apple Pay", "Bank Transfer"),
                    TransactionId = faker.Random.AlphaNumeric(16),
                    ProcessedAt = processedAt
                });
            }
            else // 5% failed payments
            {
                session.Events.Append(orderId, new PaymentFailed
                {
                    OrderId = orderId,
                    PaymentId = Guid.NewGuid(),
                    Amount = amount,
                    PaymentMethod = faker.PickRandom("Credit Card", "PayPal"),
                    FailureReason = faker.PickRandom("Insufficient funds", "Card declined", "Network error"),
                    FailedAt = processedAt
                });
            }
        }
        
        return Task.CompletedTask;
    }

    /// <summary>
    /// Generate specified number of customers
    /// </summary>
    public async Task<int> GenerateCustomersAsync(int count)
    {
        await using var session = _documentStore.LightweightSession();
        
        var customers = _customerFaker.Generate(count);
        
        foreach (var customer in customers)
        {
            var registeredEvent = new CustomerRegistered
            {
                CustomerId = customer.Id,
                FirstName = customer.FirstName,
                LastName = customer.LastName,
                Email = customer.Email,
                Phone = customer.Phone,
                RegisteredAt = customer.RegisteredAt
            };
            
            session.Events.StartStream<Customer>(customer.Id, registeredEvent);
        }
        
        await session.SaveChangesAsync();
        _logger.LogInformation("Generated {Count} customers", count);
        
        return count;
    }

    /// <summary>
    /// Generate specified number of order events
    /// </summary>
    public async Task<int> GenerateEventsAsync(int eventCount)
    {
        await using var readSession = _documentStore.QuerySession();
        var customersReadOnly = await readSession.Query<Customer>().Take(100).ToListAsync();
        var customers = customersReadOnly.ToList();
        
        if (!customers.Any())
        {
            _logger.LogWarning("No customers found, generating some first...");
            await GenerateCustomersAsync(50);
            var customersAfterGeneration = await readSession.Query<Customer>().Take(50).ToListAsync();
            customers = customersAfterGeneration.ToList();
        }

        await using var session = _documentStore.LightweightSession();
        var faker = new Faker();
        var eventsGenerated = 0;
        
        while (eventsGenerated < eventCount)
        {
            var customer = faker.PickRandom(customers);
            var order = GenerateOrderForCustomer(customer.Id, DateTime.UtcNow.AddDays(faker.Random.Int(-30, 0)), 
                new DataGenerationOptions { OrderComplexity = OrderComplexity.Simple });

            // Create order events
            var events = CreateOrderEvents(order, order.PlacedAt);
            session.Events.StartStream<Order>(order.Id, events);
            
            eventsGenerated += events.Count;
        }
        
        await session.SaveChangesAsync();
        _logger.LogInformation("Generated {Count} events", eventsGenerated);
        
        return eventsGenerated;
    }

    private List<string> GenerateProducts()
    {
        return new List<string>
        {
            "LAPTOP001", "PHONE002", "TABLET003", "WATCH004", "HEADPHONES005",
            "CAMERA006", "KEYBOARD007", "MOUSE008", "MONITOR009", "SPEAKER010",
            "BOOK011", "SHIRT012", "PANTS013", "SHOES014", "HAT015",
            "COFFEE016", "TEA017", "CHOCOLATE018", "COOKIES019", "WATER020",
            "CHAIR021", "DESK022", "LAMP023", "CUSHION024", "BLANKET025",
            "GAME026", "PUZZLE027", "TOY028", "BALL029", "BIKE030"
        };
    }

    private string GetProductName(string productId)
    {
        return productId switch
        {
            "LAPTOP001" => "Premium Laptop",
            "PHONE002" => "Smartphone Pro",
            "TABLET003" => "Tablet Air",
            "WATCH004" => "Smart Watch",
            "HEADPHONES005" => "Wireless Headphones",
            _ => $"Product {productId}"
        };
    }
}

/// <summary>
/// Options for data generation
/// </summary>
public class DataGenerationOptions
{
    public int CustomerCount { get; set; } = 100;
    public int OrderCount { get; set; } = 500;
    public int DaysOfHistory { get; set; } = 30;
    public OrderComplexity OrderComplexity { get; set; } = OrderComplexity.Medium;
    public bool IncludeUserActivity { get; set; } = true;
    public bool IncludePaymentEvents { get; set; } = true;
}

public enum OrderComplexity
{
    Simple,   // 1-3 items per order
    Medium,   // 2-7 items per order
    Complex   // 5-15 items per order
}

/// <summary>
/// Result of data generation operation
/// </summary>
public class DataGenerationResult
{
    public int CustomersCreated { get; set; }
    public int OrdersCreated { get; set; }
    public int ActivityEventsCreated { get; set; }
    public int PaymentEventsCreated { get; set; }
    public DateTime CompletedAt { get; set; }
    public TimeSpan Duration => CompletedAt - StartedAt;
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
}