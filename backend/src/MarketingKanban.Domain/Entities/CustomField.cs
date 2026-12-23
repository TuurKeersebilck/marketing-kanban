using System.Globalization;

namespace MarketingKanban.Domain.Entities;

public enum CustomFieldType
{
    Text,
    Number,
    Date,
    /// <summary>One of the field's own options.</summary>
    Dropdown,
    Checkbox,
}

/// <summary>
/// A property a board added to its tickets (business-rules#Custom fields, #197). The type never changes after creating,
/// because the stored values belong to it. Names are unique on the board, case-insensitive.
/// </summary>
public class CustomField : IDeletable
{
    public const int MaxNameLength = 50;
    public const int MaxPerBoard = 20;
    public const int MaxOptions = 50;
    public const int MaxTextLength = 500;

    /// <summary>Below a trillion, so a number stays exact in every browser too.</summary>
    public const decimal NumberLimit = 1_000_000_000_000m;

    public Guid Id { get; set; }
    public Guid BoardId { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public CustomFieldType Type { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public Board Board { get; set; } = null!;
    /// <summary>Only for a <see cref="CustomFieldType.Dropdown"/>.</summary>
    public List<CustomFieldOption> Options { get; } = [];

    public static string Normalize(string name) => name.ToUpperInvariant();

    /// <summary>The name in the board's field order (<see cref="Board.FieldOrder"/>).</summary>
    public string Key => KeyOf(Id);
    public static string KeyOf(Guid id) => id.ToString();

    /// <summary>
    /// What is stored for <paramref name="value"/>, always written the same way: trimmed text, <c>1250.5</c>,
    /// <c>2026-12-24</c>, <c>true</c>, or an option's id. Null is "nothing filled in" (an unticked checkbox too).
    /// False when the value doesn't fit the type.
    /// </summary>
    public bool TryRead(string? value, out string? stored)
    {
        stored = null;
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            return true;
        switch (Type)
        {
            case CustomFieldType.Text:
                // One line: a pasted line break becomes a space, other control characters go (Postgres refuses \0).
                stored = new string([.. value.ReplaceLineEndings(" ").Where(c => !char.IsControl(c))]).Trim();
                if (stored.Length == 0)
                    stored = null;
                return stored is null || stored.Length <= MaxTextLength;
            case CustomFieldType.Number:
                if (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                    || Math.Abs(number) >= NumberLimit || decimal.Round(number, 2) != number)
                    return false;
                stored = (number == 0 ? 0 : number).ToString("0.##", CultureInfo.InvariantCulture); // -0 is 0
                return true;
            case CustomFieldType.Date:
                // The years a calendar shows: while someone types 2026, a date field passes through 0002 and 0020.
                if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date.Year is < 1900 or > 2200)
                    return false;
                stored = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return true;
            case CustomFieldType.Checkbox:
                stored = value == "true" ? value : null;
                return value is "true" or "false";
            case CustomFieldType.Dropdown:
                if (!Guid.TryParse(value, out var id) || Options.All(o => o.Id != id))
                    return false;
                stored = id.ToString();
                return true;
            default:
                return false;
        }
    }

    /// <summary>A stored value the way people read it, for the activity and AI assistants. Null when nothing is filled in.</summary>
    public string? Show(string? stored) => Type switch
    {
        CustomFieldType.Checkbox => stored is null ? "No" : "Yes",
        CustomFieldType.Dropdown => Options.Find(o => o.Id.ToString() == stored)?.Name,
        _ => stored,
    };
}

/// <summary>A choice of a dropdown field. Renaming keeps the values; deleting one clears it on its tickets.</summary>
public class CustomFieldOption
{
    public Guid Id { get; set; }
    public Guid FieldId { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    /// <summary>Order in the list, as added.</summary>
    public int Position { get; set; }

    public CustomField Field { get; set; } = null!;
}

/// <summary>What a ticket has in a custom field; no row means nothing. Removed with the ticket, the field or the chosen option.</summary>
public class TicketFieldValue
{
    public Guid TicketId { get; set; }
    public Guid FieldId { get; set; }

    /// <summary>As <see cref="CustomField.TryRead"/> writes it. Null for a dropdown.</summary>
    public string? Value { get; set; }
    /// <summary>For a dropdown.</summary>
    public Guid? OptionId { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public CustomField Field { get; set; } = null!;
    public CustomFieldOption? Option { get; set; }
}
