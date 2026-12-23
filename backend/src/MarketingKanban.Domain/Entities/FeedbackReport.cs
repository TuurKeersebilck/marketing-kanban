using System.Globalization;
using System.Text;

namespace MarketingKanban.Domain.Entities;

public enum FeedbackType { Problem, Change }

/// <summary>What is asked, in the order it is shown.</summary>
public enum FeedbackQuestion { Did, Expected, Happened, Frequency, Impact, Goal, CurrentWay, Idea, Importance }

/// <summary>
/// A problem with the app, or a wish for it, sent through someone's AI assistant (#198). For the admins, in Settings →
/// Workspace → Feedback. Not a ticket: it never shows up on a board.
/// </summary>
public class FeedbackReport
{
    public const int MinSummaryLength = 10;
    public const int MaxSummaryLength = 150;
    public const int MaxAnswerLength = 2000;
    public const int MaxPerDay = 10;
    public const int MaxVersionLength = 20;

    public Guid Id { get; set; }
    public FeedbackType Type { get; set; }
    public string Summary { get; set; } = "";
    public Guid ReporterId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The app's version at that moment, such as 0.12.0.</summary>
    public string AppVersion { get; set; } = "";

    /// <summary>Null while it is open.</summary>
    public DateTimeOffset? DoneAt { get; set; }

    public User Reporter { get; set; } = null!;
    public List<FeedbackAnswer> Answers { get; set; } = [];

    /// <summary>What has to be answered, and from how many characters on it can be an answer.</summary>
    public static IReadOnlyDictionary<FeedbackQuestion, int> Required(FeedbackType type) => type == FeedbackType.Problem
        ? new Dictionary<FeedbackQuestion, int>
        {
            [FeedbackQuestion.Did] = 10, [FeedbackQuestion.Expected] = 10, [FeedbackQuestion.Happened] = 10,
            [FeedbackQuestion.Frequency] = 4, [FeedbackQuestion.Impact] = 4,
        }
        : new Dictionary<FeedbackQuestion, int>
        {
            [FeedbackQuestion.Goal] = 10, [FeedbackQuestion.CurrentWay] = 10, [FeedbackQuestion.Idea] = 10, [FeedbackQuestion.Importance] = 4,
        };

    /// <summary>
    /// Plain text as it can be read: without control characters and invisible ones, so a copy to an issue or an AI
    /// assistant holds nothing the admin didn't see. Only line breaks, tabs and the joiners that emoji and some scripts need stay.
    /// </summary>
    public static string Clean(string? text, bool singleLine = false)
    {
        var clean = new StringBuilder();
        foreach (var rune in (text ?? "").ReplaceLineEndings("\n").EnumerateRunes())
        {
            if (rune.Value is '\n' or '\t')
                clean.Append(singleLine ? ' ' : (char)rune.Value);
            else if (rune.Value is 0x200C or 0x200D
                     || Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned))
                clean.Append(rune.ToString());
        }
        return clean.ToString().Trim();
    }
}

public class FeedbackAnswer
{
    public Guid ReportId { get; set; }
    public FeedbackQuestion Question { get; set; }
    public string Text { get; set; } = "";
}
