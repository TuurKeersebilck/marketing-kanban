using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Tests.Boards;

/// <summary>business-rules#Custom fields: what fits each type, and how it is stored and read out (#197). No database.</summary>
public class CustomFieldValueTests
{
    private static readonly CustomFieldOption Shop = new() { Id = Guid.Parse("11111111-aaaa-4111-8111-111111111111"), Name = "Web shop" };

    private static CustomField Field(CustomFieldType type)
    {
        var field = new CustomField { Type = type };
        if (type == CustomFieldType.Dropdown)
            field.Options.Add(Shop);
        return field;
    }

    [Theory]
    [InlineData(CustomFieldType.Text, "  Winter sale ", "Winter sale")]
    [InlineData(CustomFieldType.Text, "two\r\nlines\0", "two lines")]
    [InlineData(CustomFieldType.Text, "\0", null)]
    [InlineData(CustomFieldType.Text, "<b>x</b>", "<b>x</b>")] // plain text: the screen escapes it
    [InlineData(CustomFieldType.Number, "1250.50", "1250.5")]
    [InlineData(CustomFieldType.Number, "-3", "-3")]
    [InlineData(CustomFieldType.Number, "-0.00", "0")]
    [InlineData(CustomFieldType.Number, "0", "0")] // filled in, not empty
    [InlineData(CustomFieldType.Number, "999999999999.99", "999999999999.99")]
    [InlineData(CustomFieldType.Date, "2028-02-29", "2028-02-29")]
    [InlineData(CustomFieldType.Checkbox, "true", "true")]
    [InlineData(CustomFieldType.Checkbox, "false", null)]
    [InlineData(CustomFieldType.Dropdown, "11111111-AAAA-4111-8111-111111111111", "11111111-aaaa-4111-8111-111111111111")]
    public void Values_that_fit_are_stored_one_way(CustomFieldType type, string value, string? stored)
    {
        Assert.True(Field(type).TryRead(value, out var result));
        Assert.Equal(stored, result);
    }

    [Theory]
    [InlineData(CustomFieldType.Number, "12abc")]
    [InlineData(CustomFieldType.Number, "1.005")]
    [InlineData(CustomFieldType.Number, "1,250")]
    [InlineData(CustomFieldType.Number, "1e3")]
    [InlineData(CustomFieldType.Number, "NaN")]
    [InlineData(CustomFieldType.Number, "1000000000000")]
    [InlineData(CustomFieldType.Number, "99999999999999999999999999999999999")]
    [InlineData(CustomFieldType.Date, "2026-02-30")]
    [InlineData(CustomFieldType.Date, "24/12/2026")]
    [InlineData(CustomFieldType.Date, "0002-12-24")]
    [InlineData(CustomFieldType.Date, "2201-01-01")]
    [InlineData(CustomFieldType.Checkbox, "yes")]
    [InlineData(CustomFieldType.Dropdown, "Web shop")]
    [InlineData(CustomFieldType.Dropdown, "22222222-aaaa-4111-8111-111111111111")]
    public void Values_that_do_not_fit_are_refused(CustomFieldType type, string value) =>
        Assert.False(Field(type).TryRead(value, out _));

    [Fact]
    public void Nothing_filled_in_fits_every_type_and_a_long_text_does_not()
    {
        foreach (var type in Enum.GetValues<CustomFieldType>())
            foreach (var empty in new[] { null, "", "  " })
            {
                Assert.True(Field(type).TryRead(empty, out var stored));
                Assert.Null(stored);
            }
        Assert.True(Field(CustomFieldType.Text).TryRead(new string('a', CustomField.MaxTextLength), out _));
        Assert.False(Field(CustomFieldType.Text).TryRead(new string('a', CustomField.MaxTextLength + 1), out _));
    }

    [Fact]
    public void People_read_an_options_name_and_yes_or_no()
    {
        Assert.Equal("Web shop", Field(CustomFieldType.Dropdown).Show(Shop.Id.ToString()));
        Assert.Null(Field(CustomFieldType.Dropdown).Show(null));
        Assert.Equal(("Yes", "No"), (Field(CustomFieldType.Checkbox).Show("true"), Field(CustomFieldType.Checkbox).Show(null)));
        Assert.Equal("1250.5", Field(CustomFieldType.Number).Show("1250.5"));
    }
}
