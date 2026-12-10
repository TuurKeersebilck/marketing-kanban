using MarketingKanban.Tests.Api;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Security;

/// <summary>
/// Pins who can reach every endpoint. Adding an endpoint, or changing how an existing one is
/// protected, fails these tests until the table below is updated: access is always a deliberate
/// decision, never inherited by accident from the controller an action was pasted into.
/// Board-level permissions are checked in services; when the permission model (#6) adds endpoint
/// metadata for them, the Access strings here gain the permission names.
/// </summary>
public class AuthorizationContractTests
{
    private const string Anonymous = EndpointInventory.Anonymous;

    /// <summary>Every endpoint and its access. Keep sorted by route. Explain each Anonymous entry.</summary>
    private static readonly Dictionary<string, string> Contract = new()
    {
        // Docker healthcheck; reports only Healthy/Unhealthy.
        ["ANY /api/health"] = Anonymous,
    };

    [Fact]
    public void Every_endpoint_declares_its_access_explicitly()
    {
        var undeclared = EndpointInventory.Read()
            .Where(e => e.Access == EndpointInventory.Undeclared)
            .Select(e => e.Route)
            .ToList();

        Assert.True(undeclared.Count == 0,
            "Add [Authorize] or [AllowAnonymous] (on the controller or action) to: " + string.Join(", ", undeclared));
    }

    [Fact]
    public void Every_endpoint_matches_the_contract()
    {
        var actual = EndpointInventory.Read().ToDictionary(e => e.Route, e => e.Access);

        var problems = new List<string>();
        foreach (var (route, access) in actual)
        {
            if (!Contract.TryGetValue(route, out var expected))
                problems.Add($"NEW      {route} is {access}: add it to the contract");
            else if (expected != access)
                problems.Add($"CHANGED  {route} is {access}, contract says {expected}");
        }
        foreach (var route in Contract.Keys.Except(actual.Keys))
            problems.Add($"STALE    {route} is in the contract but no longer exists");

        Assert.True(problems.Count == 0, "Authorization contract violations:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void An_unprotected_new_endpoint_is_caught()
    {
        // The test-only controller in ApiPipelineTests has no [Authorize]/[AllowAnonymous]:
        // exactly the mistake these tests exist to catch.
        using var factory = new FactoryWithTestController();

        var inventory = EndpointInventory.Read(factory);

        var testEndpoint = Assert.Single(inventory, e => e.Route == "GET /api/pipeline-test/missing");
        Assert.Equal(EndpointInventory.Undeclared, testEndpoint.Access);
        Assert.DoesNotContain(testEndpoint.Route, Contract.Keys);
    }

    private sealed class FactoryWithTestController() : ApiFactory(UnusedDatabase, "Production")
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
                services.AddControllers().AddApplicationPart(typeof(PipelineTestController).Assembly));
        }
    }
}
