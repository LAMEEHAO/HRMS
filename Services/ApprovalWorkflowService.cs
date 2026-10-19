namespace HrmsLogin.Services;

public interface IApprovalWorkflowService
{
    Task<long> StartAsync(
        string moduleKey,
        string requestType,
        string requestId,
        long submittedByEmployeeId,
        decimal requestAmount,
        CancellationToken cancellationToken = default);

    Task ApproveAsync(
        long approvalInstanceId,
        long approvalInstanceStepId,
        string? comments,
        CancellationToken cancellationToken = default);

    Task RejectAsync(
        long approvalInstanceId,
        long approvalInstanceStepId,
        string comments,
        CancellationToken cancellationToken = default);

    Task ReturnForCorrectionAsync(
        long approvalInstanceId,
        long approvalInstanceStepId,
        string comments,
        CancellationToken cancellationToken = default);
}