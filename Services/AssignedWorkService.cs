namespace HrmsLogin.Services;

public sealed record AssignedWorkItem(long Id, string Section, string? Employee, string Context, DateOnly? Due, string Action)
{
    public bool IsFeedback => AppraisalAuthorization.AssignedFeedbackRoutes.Contains(Section);
}

public interface IAssignedWorkService
{
    Task<IReadOnlyList<AssignedWorkItem>> PendingAsync(CancellationToken ct);
}

public sealed class AssignedWorkService(AppraisalService appraisals, FeedbackService feedback) : IAssignedWorkService
{
    private Task<IReadOnlyList<AssignedWorkItem>>? pending;

    public Task<IReadOnlyList<AssignedWorkItem>> PendingAsync(CancellationToken ct) => pending ??= LoadAsync(ct);

    private async Task<IReadOnlyList<AssignedWorkItem>> LoadAsync(CancellationToken ct)
    {
        var (_, appraisalTasks) = await appraisals.AssignedAppraisalTasksAsync(ct);
        return Order(appraisalTasks.Concat(await feedback.AssignedFeedbackTasksAsync(ct)));
    }

    internal static IReadOnlyList<AssignedWorkItem> Order(IEnumerable<AssignedWorkItem> tasks) => tasks
        .OrderBy(item => item.Due ?? DateOnly.MaxValue).ThenBy(item => item.Section).ThenBy(item => item.Id).ToArray();
}
