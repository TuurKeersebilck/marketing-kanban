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
    /// assistant holds nothing the admin didn't see. Only line breaks and tabs stay, and what emoji and some scripts are
    /// built with: one joiner after a character outside ASCII, one emoji style after something that isn't a letter.
    /// </summary>
    public static string Clean(string? text, bool singleLine = false)
    {
        var clean = new StringBuilder();
        var last = new Rune(' ');
        foreach (var rune in (text ?? "").ReplaceLineEndings("\n").EnumerateRunes())
        {
            var keep = rune.Value switch
            {
                '\n' or '\t' => true,
                0x200C or 0x200D => !last.IsAscii && !IsJoiner(last),
                0xFE0E or 0xFE0F => !Rune.IsLetter(last) && !Rune.IsWhiteSpace(last) && !IsJoiner(last) && !IsStyle(last),
                _ => !IsInvisible(rune),
            };
            if (!keep)
                continue;
            clean.Append(singleLine && (rune.Value is '\n' or '\t') ? " " : rune.ToString());
            last = rune;
        }
        return clean.ToString().Trim();
    }

    private static bool IsJoiner(Rune rune) => rune.Value is 0x200C or 0x200D;
    private static bool IsStyle(Rune rune) => rune.Value is 0xFE0E or 0xFE0F;

    /// <summary>Also the ones Unicode calls letters or marks but nothing draws: fillers and variation selectors, which can hide any text.</summary>
    private static bool IsInvisible(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
        || rune.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x3164 or 0xFFA0
            or (>= 0xFE00 and <= 0xFE0D) or (>= 0xE0000 and <= 0xE0FFF);
}

public class FeedbackAnswer
{
    public Guid ReportId { get; set; }
    public FeedbackQuestion Question { get; set; }
    public string Text { get; set; } = "";
}
