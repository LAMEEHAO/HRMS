namespace HrmsLogin.Models.Approvals;

public enum ApprovalApproverType
{
    EmployeeManager = 1,
    SpecificEmployee = 2,
    Role = 3,
}

public enum ApprovalWorkflowVersionStatus
{
    Draft = 1,
    Published = 2,
    Retired = 3,
}

public enum ApprovalInstanceStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4,
    ReturnedForCorrection = 5,
}

public enum ApprovalStepStatus
{
    Waiting = 1,
    Pending = 2,
    Approved = 3,
    Rejected = 4,
    Skipped = 5,
    ReturnedForCorrection = 6,
}

public enum ApprovalActionType
{
    Submitted = 1,
    Approved = 2,
    Rejected = 3,
    ReturnedForCorrection = 4,
    Reassigned = 5,
    Delegated = 6,
    Cancelled = 7,
    StepSkipped = 8,
}
