namespace HrmsLogin.Options;

public sealed class NotificationOptions
{
    public bool Enabled { get; set; } = true;
    public bool EmailDeliveryEnabled { get; set; } = true;
    public string PublicBaseUrl { get; set; } = "";
    public int PollSeconds { get; set; } = 5;
    public int ReminderHours { get; set; } = 24;
    public int MaxReminders { get; set; } = 3;
    public string[] ApproverRoleCodes { get; set; } = ["HR_MANAGER", "SUPER_ADMIN"];
}
