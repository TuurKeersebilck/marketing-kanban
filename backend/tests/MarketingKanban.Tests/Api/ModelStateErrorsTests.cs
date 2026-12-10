using MarketingKanban.Api.Middleware;

namespace MarketingKanban.Tests.Api;

public class ModelStateErrorsTests
{
    [Theory]
    [InlineData("$.title", "title")]
    [InlineData("$.dueDate", "dueDate")]
    [InlineData("$.links[0].Url", "links[0].url")]
    [InlineData("Title", "title")]
    [InlineData("$", "body")]
    [InlineData("", "body")]
    public void Keys_are_normalized_for_form_fields(string raw, string expected) =>
        Assert.Equal(expected, ModelStateErrors.NormalizeKey(raw));
}
