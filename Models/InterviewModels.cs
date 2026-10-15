namespace HrmsLogin.Models;

public sealed partial class ApplicationInterview
{
    public long? ScorecardTemplateId { get; set; }
    public string? CriteriaJson { get; set; }
    public string? InterviewMode { get; set; }
    public string? SchedulingNotes { get; set; }
    public DateTimeOffset? EvaluationsReleasedAt { get; set; }
    public long? EvaluationsReleasedBy { get; set; }
    public DateTimeOffset? OnHoldAt { get; set; }
    public long? InterviewerEmployeeId { get; set; }
    public DateTimeOffset? SlotBookedAt { get; set; }
    public string? CandidateIpAddress { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
}

public sealed class InterviewerAvailability
{
    public static readonly int[] AllowedSlotDurations = [15, 30, 45, 60, 90, 120];

    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeId { get; set; }
    public long? UserId { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int SlotDurationMinutes { get; set; } = 30;
    public bool IsRecurring { get; set; }
    public int? DayOfWeek { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class InterviewerAvailabilityInput
{
    public long? Id { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int SlotDurationMinutes { get; set; } = 30;
    public bool IsRecurring { get; set; }
    public int? DayOfWeek { get; set; }
}

public sealed class InterviewerSlotView
{
    public long AvailabilityId { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int DurationMinutes => Math.Max(1, (int)Math.Round((EndTime - StartTime).TotalMinutes));
    public DateTimeOffset StartTimeOffset { get; set; }
    public DateTimeOffset EndTimeOffset { get; set; }
    public bool IsBooked { get; set; }
    public bool IsPast { get; set; }
    public long? InterviewId { get; set; }
    public string? CandidateName { get; set; }
    public string? VacancyTitle { get; set; }
    public int? RoundNo { get; set; }
    public string? StatusCode { get; set; }
}

public sealed class CalendarDayCell
{
    public DateOnly Date { get; set; }
    public bool IsCurrentMonth { get; set; }
    public bool IsToday { get; set; }
    public int OpenSlotsCount { get; set; }
    public int BookedInterviewsCount { get; set; }
    public List<InterviewerSlotView> Slots { get; set; } = [];
}

public sealed class MonthlyCalendarView
{
    public int Year { get; set; }
    public int Month { get; set; }
    public string MonthName { get; set; } = "";
    public int PrevYear { get; set; }
    public int PrevMonth { get; set; }
    public int NextYear { get; set; }
    public int NextMonth { get; set; }
    public List<CalendarDayCell> Days { get; set; } = [];
}

public sealed record CandidateBookingDateGroup(DateOnly Date, string DayFormatted, List<CandidateBookingSlotItem> Slots);
public sealed record CandidateBookingSlotItem(TimeOnly StartTime, TimeOnly EndTime, string Label, int DurationMinutes = 30);

public sealed class CandidateBookingPortalView
{
    public long InterviewId { get; set; }
    public long ApplicationId { get; set; }
    public string CandidateName { get; set; } = "";
    public string CandidateEmail { get; set; } = "";
    public string VacancyTitle { get; set; } = "";
    public string PositionTitle { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public int RoundNo { get; set; }
    public string InterviewMode { get; set; } = "VIRTUAL";
    public string? Location { get; set; }
    public string? MeetingUrl { get; set; }
    public string InterviewerName { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTimeOffset ScheduledStart { get; set; }
    public DateTimeOffset ScheduledEnd { get; set; }
    public DateTimeOffset? SlotBookedAt { get; set; }
    public string TimezoneId { get; set; } = "UTC";
    public string TimezoneOffsetFormatted { get; set; } = "UTC+00:00";
    public List<CandidateBookingDateGroup> AvailableDateGroups { get; set; } = [];
}

public sealed class InterviewScorecardTemplate
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string Name { get; set; } = "";
    public long? PositionId { get; set; }
    public long? VacancyId { get; set; }
    public int? RoundNo { get; set; }
    public bool IsActive { get; set; } = true;
    public string CriteriaJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class InterviewFeedbackRevision
{
    public long Id { get; set; }
    public long FeedbackId { get; set; }
    public int Revision { get; set; }
    public byte[] SubmissionCiphertext { get; set; } = [];
    public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
}

public sealed class InterviewEvent
{
    public long Id { get; set; }
    public long InterviewId { get; set; }
    public string Action { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
}
