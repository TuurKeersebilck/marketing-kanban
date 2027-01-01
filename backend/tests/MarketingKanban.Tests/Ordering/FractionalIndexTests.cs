using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Ordering;

namespace MarketingKanban.Tests.Ordering;

public class FractionalIndexTests
{
    private static void AssertBetween(string? before, string? after)
    {
        var key = FractionalIndex.Between(before, after);
        if (before is not null) Assert.True(string.CompareOrdinal(before, key) < 0, $"{before} < {key}");
        if (after is not null) Assert.True(string.CompareOrdinal(key, after) < 0, $"{key} < {after}");
        Assert.False(key.EndsWith('0'), key);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "a0")]
    [InlineData("a4", null)]
    [InlineData("a0", "a1")]
    [InlineData("a1", "a2")]
    [InlineData("Z", "a")]
    [InlineData("a", "a1")]
    [InlineData("a0", "a01")]
    [InlineData("zz", null)]
    [InlineData(null, "01")]
    [InlineData("y", "z")]
    public void A_key_sorts_strictly_between_its_neighbours(string? before, string? after) => AssertBetween(before, after);

    [Fact]
    public void Inserting_again_and_again_at_the_same_spot_keeps_working()
    {
        // Always between the last key and the right neighbour, then always between the left neighbour and it.
        var right = "a1";
        var left = "a0";
        for (var i = 0; i < 200; i++)
        {
            var key = FractionalIndex.Between(left, right);
            Assert.True(string.CompareOrdinal(left, key) < 0 && string.CompareOrdinal(key, right) < 0);
            if (i % 2 == 0) right = key; else left = key;
        }
        Assert.True(left.Length < 50, left);
    }

    [Fact]
    public void Thousands_of_appends_and_prepends_keep_keys_short()
    {
        // New tickets go to the bottom of a column: the Position column holds at most 100 characters.
        var last = "a4";
        for (var i = 0; i < 5000; i++)
        {
            var next = FractionalIndex.Between(last, null);
            Assert.True(string.CompareOrdinal(last, next) < 0);
            last = next;
        }
        Assert.True(last.Length <= 100, $"{last.Length}");

        var first = "a0";
        for (var i = 0; i < 5000; i++)
        {
            var next = FractionalIndex.Between(null, first);
            Assert.True(string.CompareOrdinal(next, first) < 0, $"{next} < {first}");
            Assert.False(next.EndsWith('0'), next);
            first = next;
        }
        Assert.True(first.Length <= 100, $"{first.Length}");
    }

    [Fact]
    public void The_default_column_positions_leave_room_everywhere()
    {
        var positions = Column.Defaults.Select(c => c.Position).ToList();
        AssertBetween(null, positions[0]);
        for (var i = 1; i < positions.Count; i++) AssertBetween(positions[i - 1], positions[i]);
        AssertBetween(positions[^1], null);
    }

    [Theory]
    [InlineData("a1", "a1")]
    [InlineData("b", "a")]
    [InlineData("a", "a0")] // equal as fractions: nothing fits
    [InlineData("a-", null)]
    public void Impossible_or_invalid_input_throws(string before, string? after) =>
        Assert.Throws<ArgumentException>(() => FractionalIndex.Between(before, after));

    /// <summary>For an import (#255): a column's position can be 100 characters, and a list any length.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(61)]
    [InlineData(62)]
    [InlineData(3_844)]
    [InlineData(10_000)]
    public void A_series_is_in_order_short_and_has_room_everywhere(int count)
    {
        var keys = FractionalIndex.Series(count);

        Assert.Equal(count, keys.Count);
        Assert.Equal(keys, keys.Distinct().Order(StringComparer.Ordinal));
        Assert.All(keys, k => Assert.InRange(k.Length, 2, 4));
        for (var i = 0; i <= count; i++)
        {
            var (before, after) = (i > 0 ? keys[i - 1] : null, i < count ? keys[i] : null);
            var between = FractionalIndex.Between(before, after);
            Assert.True((before is null || string.CompareOrdinal(before, between) < 0) && (after is null || string.CompareOrdinal(between, after) < 0));
        }
    }
}
