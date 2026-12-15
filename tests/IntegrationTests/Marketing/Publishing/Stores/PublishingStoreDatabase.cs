using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// One isolated, migrated database for the SQL Server publishing store tests, created and dropped by the test infrastructure.
/// It never connects to an existing database (the name is generated) and applies the real migrations to the new database only.
/// </summary>
public sealed class PublishingStoreDatabase : IAsyncLifetime
{
    private readonly List<IsolatedDatabase> _freshDatabases = [];
    private IsolatedDatabase? _database;

    /// <summary>Gets the connection string of the isolated database.</summary>
    public string ConnectionString => (_database ?? throw new InvalidOperationException("The database is not created yet.")).Db.ConnectionString;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _database = await IsolatedDatabase.CreateAsync();
        await using PenguinPlankDbContext context = _database.Db.CreateContext();
        await context.Database.MigrateAsync();
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        foreach (IsolatedDatabase fresh in _freshDatabases)
        {
            await fresh.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    /// <summary>Creates the store harness; each operation of each store uses its own context and connection.</summary>
    /// <param name="interceptor">An optional command interceptor, for the fault-injection tests.</param>
    /// <returns>The harness.</returns>
    internal SqlPublishingStoreHarness CreateHarness(IInterceptor? interceptor = null) => new(CreateFactory(interceptor));

    /// <summary>
    /// Creates a harness over a NEW isolated, migrated database that is dropped when the fixture is disposed. Used by contract tests that rely on an empty database (fixed token hashes, parent rows that never existed).
    /// </summary>
    /// <returns>The harness.</returns>
    internal SqlPublishingStoreHarness CreateFreshHarness()
    {
        IsolatedDatabase fresh = IsolatedDatabase.CreateAsync().GetAwaiter().GetResult();
        _freshDatabases.Add(fresh);
        using PenguinPlankDbContext context = fresh.Db.CreateContext();
        context.Database.Migrate();
        return new SqlPublishingStoreHarness(new TestContextFactory(fresh.Db.ConnectionString, null));
    }

    /// <summary>Creates a context factory over the isolated database.</summary>
    /// <param name="interceptor">An optional command interceptor.</param>
    /// <returns>The factory.</returns>
    internal TestContextFactory CreateFactory(IInterceptor? interceptor = null) => new(ConnectionString, interceptor);

    /// <summary>Opens a raw context for assertions that read tables directly.</summary>
    /// <returns>A new context.</returns>
    internal PenguinPlankDbContext CreateContext() => CreateFactory().CreateDbContext();
}

/// <summary>The xUnit collection that shares one <see cref="PublishingStoreDatabase"/> between the SQL Server store test classes.</summary>
[CollectionDefinition(Name)]
public sealed class PublishingStoreTestGroup : ICollectionFixture<PublishingStoreDatabase>
{
    /// <summary>The collection name.</summary>
    public const string Name = "PublishingStoreDatabase";
}

/// <summary>A context factory over one connection string, with an optional interceptor and no retrying execution strategy.</summary>
internal sealed class TestContextFactory : IDbContextFactory<PenguinPlankDbContext>
{
    private readonly DbContextOptions<PenguinPlankDbContext> _options;

    public TestContextFactory(string connectionString, IInterceptor? interceptor)
    {
        DbContextOptionsBuilder<PenguinPlankDbContext> builder = new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(connectionString);
        if (interceptor is not null)
        {
            builder.AddInterceptors(interceptor);
        }

        _options = builder.Options;
    }

    public PenguinPlankDbContext CreateDbContext() => new(_options);
}
