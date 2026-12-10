using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using SmartQueue.Api.Data;

namespace SmartQueue.Tests;

/// <summary>
/// Resolves the PostgreSQL connection string used for real database concurrency tests.
/// </summary>
internal static class PostgresTestConnectionResolver
{
    private const string TestDatabaseName = "smart_queue_test";
    private const string DefaultFallbackConnection =
        "Host=localhost;Port=5432;Database=smart_queue_test;Username=postgres;Password=postgres";

    public static string ResolveConnectionString()
    {
        var fromEnv = Environment.GetEnvironmentVariable("SMARTQUEUE_TEST_CONNECTION");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv;
        }

        var devSettingsPath = FindDevSettingsPath();
        if (devSettingsPath is not null)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(devSettingsPath));
            if (doc.RootElement.TryGetProperty("ConnectionStrings", out var connStrings) &&
                connStrings.TryGetProperty("DefaultConnection", out var defaultConn))
            {
                var raw = defaultConn.GetString();
                if (!string.IsNullOrWhiteSpace(raw) &&
                    !raw.Contains("YOUR_POSTGRES_PASSWORD", StringComparison.Ordinal))
                {
                    var builder = new NpgsqlConnectionStringBuilder(raw)
                    {
                        Database = TestDatabaseName
                    };
                    return builder.ConnectionString;
                }
            }
        }

        return DefaultFallbackConnection;
    }

    private static string? FindDevSettingsPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "SmartQueue.Api", "appsettings.Development.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}

/// <summary>
/// Runs a fact only when a PostgreSQL server is reachable for real concurrency testing.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class PostgresFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> SkipReason = new(CheckAvailability);

    public PostgresFactAttribute()
    {
        var reason = SkipReason.Value;
        if (reason is not null)
        {
            Skip = reason;
        }
    }

    private static string? CheckAvailability()
    {
        try
        {
            var connString = PostgresTestConnectionResolver.ResolveConnectionString();
            var builder = new NpgsqlConnectionStringBuilder(connString)
            {
                Database = "postgres",
                Timeout = 2,
                CommandTimeout = 2
            };

            using var connection = new NpgsqlConnection(builder.ConnectionString);
            connection.Open();
            return null;
        }
        catch
        {
            return "PostgreSQL test server is not reachable. Set SMARTQUEUE_TEST_CONNECTION to run concurrency tests.";
        }
    }
}

/// <summary>
/// WebApplicationFactory backed by a dedicated PostgreSQL test database for concurrency integration tests.
/// </summary>
public sealed class PostgresWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString = PostgresTestConnectionResolver.ResolveConnectionString();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<AppDbContext>();

            services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(_connectionString));
        });
    }

    public async Task InitializeCleanDatabaseAsync()
    {
        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dbContext.Database.MigrateAsync();
        await dbContext.Database.ExecuteSqlRawAsync("TRUNCATE TABLE queue_entries RESTART IDENTITY;");
    }
}
