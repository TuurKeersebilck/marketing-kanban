namespace MarketingKanban.Domain.Ordering;

/// <summary>
/// Position keys that sort as plain strings (byte order, collation "C" in the database) and always
/// leave room for another key between any two. A key is read as the digits of a fraction in base
/// 62 ("0" &lt; "9" &lt; "A" &lt; "Z" &lt; "a" &lt; "z", which is also their byte order).
/// Generated keys never end in "0", so there is always room after them.
/// </summary>
public static class FractionalIndex
{
    private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private const int Base = 62;

    /// <summary>
    /// A key strictly between <paramref name="before"/> and <paramref name="after"/>; null means
    /// "no neighbour on that side". Throws when nothing fits (<paramref name="before"/> not below
    /// <paramref name="after"/>, or equal as fractions like "a" and "a0").
    /// </summary>
    public static string Between(string? before, string? after)
    {
        var low = before ?? "";
        if (!IsValid(low) || (after is not null && !IsValid(after)))
            throw new ArgumentException("Position keys contain only 0-9, A-Z and a-z.");
        if (after is not null && string.CompareOrdinal(low, after) >= 0)
            throw new ArgumentException($"'{before}' must sort before '{after}'.");

        var result = new System.Text.StringBuilder();
        if (after is null)
        {
            // Appending (new tickets at the bottom): step the first digit that can go up by one, so
            // keys grow one character per ~61 appends instead of one per ~6 with midpoints.
            for (var i = 0; ; i++)
            {
                var lo = i < low.Length ? Digits.IndexOf(low[i]) : 0;
                if (lo < Base - 1)
                    return result.Append(Digits[lo + 1]).ToString();
                result.Append(Digits[lo]);
            }
        }
        if (before is null)
        {
            // Prepending: step the first digit that can go down by one without ending in "0".
            for (var i = 0; i < after.Length; i++)
            {
                var hi = Digits.IndexOf(after[i]);
                if (hi >= 2)
                    return result.Append(Digits[hi - 1]).ToString();
                if (hi == 1)
                    return result.Append(Digits[0]).Append(Digits[Base - 1]).ToString();
                result.Append(Digits[0]);
            }
            throw new ArgumentException($"No key fits before '{after}'.");
        }

        // Between two keys: midpoints, so repeated inserts at one spot also grow slowly.
        string? upper = after;
        for (var i = 0; ; i++)
        {
            if (upper is not null && i >= upper.Length)
                throw new ArgumentException($"No key fits between '{before}' and '{after}'.");
            var lo = i < low.Length ? Digits.IndexOf(low[i]) : 0;
            var hi = upper is null ? Base : Digits.IndexOf(upper[i]);
            if (hi - lo > 1)
                return result.Append(Digits[(lo + hi) / 2]).ToString();
            result.Append(Digits[lo]);
            // One apart: from here on anything is below `after`, so only `before` bounds the rest.
            if (hi - lo == 1)
                upper = null;
        }
    }

    /// <summary>
    /// Keys for a whole list at once, in order and equally short: one by one with <see cref="Between"/> they grow with the
    /// length of the list. The digit behind the count leaves room between any two, and keeps them from ending in "0".
    /// </summary>
    public static IReadOnlyList<string> Series(int count)
    {
        var width = 1;
        for (long room = Base; room <= count; room *= Base)
            width++;
        var keys = new string[count];
        for (var i = 0; i < count; i++)
        {
            var key = new char[width + 1];
            key[width] = Digits[Base / 2];
            for (int at = width - 1, rest = i + 1; at >= 0; at--, rest /= Base)
                key[at] = Digits[rest % Base];
            keys[i] = new string(key);
        }
        return keys;
    }

    private static bool IsValid(string key) => key.All(c => Digits.Contains(c));
}
