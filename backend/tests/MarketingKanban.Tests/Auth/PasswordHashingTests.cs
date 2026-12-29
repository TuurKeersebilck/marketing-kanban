using System.Buffers.Binary;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Auth;

/// <summary>The other tests hash passwords quickly (<see cref="TestUsers.HashIterations"/>), so nothing else would notice a weak setting.</summary>
public class PasswordHashingTests
{
    private sealed class RealPasswords : ApiFactory
    {
        protected override bool FastPasswords => false;
    }

    [Fact]
    public async Task The_app_hashes_passwords_at_full_strength()
    {
        await using var factory = new RealPasswords();
        using var scope = factory.Services.CreateScope();

        var hash = Convert.FromBase64String(scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>().HashPassword(new User(), TestUsers.Password));

        // Identity's format: version (1), then the hash function (2 = HMAC-SHA512) and the number of rounds.
        Assert.Equal(1, hash[0]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(1)));
        Assert.True(BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(5)) >= 100_000);
    }
}
