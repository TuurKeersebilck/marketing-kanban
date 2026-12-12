using MarketingKanban.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MarketingKanban.Tests.Infrastructure;

/// <summary>
/// Changes a process-wide environment variable, so it runs on its own: no other test class runs
/// while it does.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    public const string Name = "process-environment";
}

[Collection(ProcessEnvironmentCollection.Name)]
public class ConnectionStringPrecedenceTests
{
    [Fact]
    public void Test_host_ignores_a_CONNECTION_STRING_environment_variable()
    {
        const string testDatabase = "Host=127.0.0.1;Port=1;Database=the_test_database;Username=x;Password=x";
        var previous = Environment.GetEnvironmentVariable("CONNECTION_STRING");
        Environment.SetEnvironmentVariable("CONNECTION_STRING", "Host=real-dev-database;Database=must_not_be_used");
        try
        {
            using var api = new ApiFactory(testDatabase);
            using var scope = api.Services.CreateScope();
            var used = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetConnectionString();

            Assert.Equal("the_test_database", new NpgsqlConnectionStringBuilder(used).Database);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CONNECTION_STRING", previous);
        }
    }
}
