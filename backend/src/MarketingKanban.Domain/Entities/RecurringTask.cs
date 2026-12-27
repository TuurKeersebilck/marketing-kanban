namespace MarketingKanban.Domain.Entities;

/// <summary>
/// A template that creates a ticket on a rhythm (business-rules#Recurring tickets). Not a ticket: editing it
/// never changes the tickets it already created. Removed with its board.
/// </summary>
public class RecurringTask : IDeletable
{
    public Guid Id { get; set; }
    public Guid BoardId { get; set; }

    /// <summary>Where its tickets are created (bottom of the column).</summary>
    public Guid ColumnId { get; set; }

    public string Title { get; set; } = "";

    /// <summary>Sanitized like a ticket description. Null: none.</summary>
    public string? Description { get; set; }

    public TicketPriority? Priority { get; set; }

    public RecurrenceFrequency Frequency { get; set; }
    public int Interval { get; set; } = 1;
    public Weekdays Weekdays { get; set; }
    public int? MonthDay { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }

    /// <summary>The next occurrence still to create; null when the rule has ended.</summary>
    public DateOnly? NextRunDate { get; set; }

    /// <summary>Paused templates create nothing; resuming continues from today (no catch-up).</summary>
    public bool IsPaused { get; set; }

    /// <summary>The generator's last failure on it; it waits an hour before trying again and goes last meanwhile.</summary>
    public DateTimeOffset? LastFailedAt { get; set; }

    public Guid CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public Board Board { get; set; } = null!;
    public Column Column { get; set; } = null!;
    public ICollection<RecurringTaskAssignee> Assignees { get; } = new List<RecurringTaskAssignee>();
    public ICollection<RecurringTaskLabel> Labels { get; } = new List<RecurringTaskLabel>();

    public RecurrenceRule Rule => new(Frequency, Interval, Weekdays, MonthDay, StartDate, EndDate);
}

/// <summary>
/// One date of a template that has been handled (#31). The primary key (template, date) makes creating it
/// twice impossible, also across restarts and parallel runs. Kept when the ticket is deleted (TicketId null).
/// </summary>
public class RecurringOccurrence
{
    public Guid RecurringTaskId { get; set; }
    public DateOnly OccurrenceDate { get; set; }
    public Guid? TicketId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class RecurringTaskAssignee
{
    public Guid RecurringTaskId { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
}

public class RecurringTaskLabel
{
    public Guid RecurringTaskId { get; set; }
    public Guid LabelId { get; set; }
    public Label Label { get; set; } = null!;
}
