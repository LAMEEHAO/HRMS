using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record AuditTrailChange(string Field, string Before, string After);

public sealed record AuditTrailRow(
    long Id,
    string EntityType,
    long? EntityId,
    DateTimeOffset When,
    string Actor,
    long? UserId,
    string Action,
    long? RecordedActionCode,
    string Outcome,
    string RequestGroup,
    IReadOnlyList<AuditTrailChange> Changes,
    string DetailNote
)
{
    public string ActorLabel { get; init; } = Actor;
    public string? TargetLabel { get; init; }
    public string Source => "audit_logs";
    public string Key => "audit:" + Id;
}

/// <summary>Allowlisted presentation only: no raw descriptions, JSON, secrets, reasons or decrypted payloads.</summary>
public static class AuditTrailDisplay
{
    private static readonly HashSet<string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        "Status",
        "IsActive",
        "Name",
        "Code",
        "GradeCode",
        "GradeName",
        "PositionId",
        "DepartmentId",
        "BranchId",
        "JobGradeId",
        "SuperiorId",
        "DefaultDays",
        "IsPaid",
        "CarryForwardAllowed",
        "MaxCarryForwardDays",
        "ColorCode",
        "Date",
        "Applicable state",
        "Paid",
        "Recurring yearly",
        "Amount",
        "BasicSalary",
        "SalaryMinimum",
        "SalaryMaximum",
        "MinimumSalary",
        "MaximumSalary",
        "Allowance",
        "Allowances",
        "Deductions",
        "GrossSalary",
        "NetSalary",
        "Rate",
        "EmployeeId",
        "PayPeriod",
        "TabungHajiEnabled",
        "TabungHajiMethod",
        "TabungHajiFixedAmount",
        "TabungHajiPercentage",
        "TabungHajiMinimumAmount",
        "TabungHajiMaximumAmount",
        "BonusEnabled",
        "BonusCalculationMethod",
        "BonusDefaultAmount",
        "BonusPercentage",
        "BonusSalaryMonths",
        "BonusRequireApproval",
        "EpfEmployeeRate",
        "EpfEmployerRateBelowThreshold",
        "EpfEmployerRateAboveThreshold",
        "EpfEmployerRateThreshold",
        "EpfPercentageCalculationThreshold",
        "SocsoEmployeeRate",
        "SocsoEmployerRate",
        "SocsoWageCeiling",
        "EisEmployeeRate",
        "EisEmployerRate",
        "EisWageCeiling",
        "PcbIndividualRelief",
        "PcbEpfReliefLimit",
        "PcbMinimumAmount",
        "PcbRoundingUnit",
        "PcbSpecificationVersion",
        "IncompleteMonthBasis",
        "IncompleteMonthFixedDays",
        "NormalHoursPerDay",
        "OrdinaryRateBasis",
        "OrdinaryRateFixedDays",
        "OtEpfApplicable",
        "OtEligibleWage",
        "OtPcbApplicable",
        "OtRateNormalDay",
        "OtRatePublicHoliday",
        "OtRateRestDay",
        "PublicHolidayWorkedDays",
        "RestDayFullDayFactor",
        "RestDayHalfDayFactor",
        "UnpaidLeaveBasis",
        "UnpaidLeaveFixedDays",
        "WorkingDaysPerMonth",
        "WorkingHoursPerDay",
        "Monday",
        "Tuesday",
        "Wednesday",
        "Thursday",
        "Friday",
        "Saturday",
        "Sunday",
    };
    private static readonly HashSet<string> ScalarFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "oldStatus",
        "newStatus",
        "status",
        "IsActive",
        "Version",
        "VersionNo",
        "stepCount",
        "ReviewerUserId",
        "AlternateUserId",
        "employeeId",
        "applicationId",
        "offerId",
        "recordId",
        "companyId",
        "roleId",
        "revision",
        "stage",
        "action",
        "IsConfigured",
        "Scope",
        "basicSalary",
        "startDate",
        "clearanceId",
        "assignmentId",
        "exitId",
        "Code",
        "oldVersion",
        "newVersion",
        "versionId",
        "sourceVersionId",
        "courseTitle",
        "title",
        "category",
        "audience",
        "targetAudience",
        "score",
        "passed",
        "passingScore",
        "certificateNumber",
        "enrolledCount",
        "modulesCount",
        "isMandatory",
        "isPublished",
        "autoEnroll",
        "dueDays",
        "hasQuiz",
        "recipientEmployeeId",
        "recipientName",
        "courseId",
        "mode",
        "sourceVersionNo",
        "changeNote",
        "learnerCount",
        "preAssignedEnrolledCount",
    };

    private static readonly Dictionary<string, string> GoalFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["title"] = "Goal title",
        ["description"] = "Description",
        ["target"] = "Target",
        ["unit"] = "Unit",
        ["direction"] = "Measurement",
        ["weight"] = "Weight",
        ["dueDate"] = "Due date",
        ["isRequired"] = "Required",
        ["sectionId"] = "Scoring section ID",
        ["parentVersionId"] = "Parent objective version ID",
        ["rollupMode"] = "Rollup mode",
        ["versionNo"] = "Version",
        ["ownerEmployeeId"] = "Owner employee ID",
        ["branchId"] = "Site ID",
        ["actual"] = "Actual",
        ["isRemoved"] = "Removed",
        ["archivedAt"] = "Archived at",
    };

    private static readonly Dictionary<string, string> CycleFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cycleCode"] = "Cycle code",
        ["cycleName"] = "Cycle name",
        ["periodStart"] = "Review period starts",
        ["periodEnd"] = "Review period ends",
        ["goalsDue"] = "Goal agreement deadline",
        ["selfDue"] = "Self-assessment deadline",
        ["managerDue"] = "Manager review deadline",
        ["finalizationDue"] = "HR finalization deadline",
        ["templateVersionId"] = "Template version ID",
        ["state"] = "Status",
    };

    private static readonly Dictionary<string, string> FeedbackRoundFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Name"] = "Name", ["State"] = "Status", ["DueDate"] = "Due date",
    };

    private static Dictionary<string, string>? AppraisalFields(string entity) => entity switch
    {
        "AppraisalGoal" => GoalFields,
        "AppraisalCycle" => CycleFields,
        "FeedbackRound" => FeedbackRoundFields,
        _ => null,
    };

    private static string FieldLabel(string entity, string field) =>
        entity == "Asset" && field is "Asset holder" or "Custody date" ? Loc.T(field)
        : (AppraisalFields(entity) ?? EmployeeAuditDetails.Fields(entity))?.TryGetValue(field, out var label) == true
            ? Loc.T(label) : field;

    private static bool HasRecordedChange(JsonElement? previous, JsonElement current)
    {
        if (current.ValueKind == JsonValueKind.Null && (previous is null || previous.Value.ValueKind == JsonValueKind.Null))
            return false;
        return previous is null || !JsonElement.DeepEquals(previous.Value, current);
    }

    private static bool Permitted(string entity, string field)
    {
        if ((AppraisalFields(entity) ?? EmployeeAuditDetails.Fields(entity)) is { } fields)
            return fields.ContainsKey(field);
        if (
            HrSetupAudit.Permitted(entity, field)
            || (entity == "Asset" && AssetAudit.Permitted(field))
        )
            return true;
        if (EmployeeAuditDetails.IsEmployeeEvent(entity))
            return false;
        if (entity == "RecruitmentFormConfig")
            return true;
        // Entity-specific schemas: a LeaveType payload cannot smuggle salary fields into a leave viewer.
        var allowed = entity switch
        {
            "PayrollSetup" => Fields,
            "EmployeeEpfSetting" => new HashSet<string>(
                [
                    "EmployeeId",
                    "Exempt",
                    "Malaysian or PR",
                    "Above 60",
                    "Employee rate",
                    "Employer rate",
                    "Effective from",
                    "Effective to",
                ],
                StringComparer.OrdinalIgnoreCase
            ),
            "EmployeeTabungHajiSetting" => new HashSet<string>(
                [
                    "EmployeeId",
                    "Method",
                    "Fixed amount",
                    "Percentage",
                    "Effective from",
                    "Effective to",
                ],
                StringComparer.OrdinalIgnoreCase
            ),
            "EmployeeBonus" => new HashSet<string>(
                ["EmployeeId", "Amount", "Status", "PayPeriod", "companyId"],
                StringComparer.OrdinalIgnoreCase
            ),
            "LeaveType" => new HashSet<string>(
                [
                    "Name",
                    "Code",
                    "DefaultDays",
                    "IsPaid",
                    "CarryForwardAllowed",
                    "MaxCarryForwardDays",
                    "IsActive",
                    "ColorCode",
                ],
                StringComparer.OrdinalIgnoreCase
            ),
            "PublicHoliday" => new HashSet<string>(
                ["Name", "Date", "Applicable state", "Paid", "Recurring yearly"],
                StringComparer.OrdinalIgnoreCase
            ),
            "WorkingShift" => new HashSet<string>(
                ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"],
                StringComparer.OrdinalIgnoreCase
            ),
            // Shift events are recorded under "DepartmentShift" (ShiftSetup page and the Employee List
            // shift assignment); "ShiftSetup" is kept so nothing recorded under that name is lost.
            "DepartmentShift" or "ShiftSetup" => new HashSet<string>(
                [
                    "Name",
                    "Assignment",
                    "Departments",
                    "Employee",
                    "Shift",
                    "Active",
                    "Observe public holidays",
                    "Rest day deduction (days)",
                    "Holiday deduction (days)",
                    "Departments released",
                    "Employees released",
                    "Monday",
                    "Tuesday",
                    "Wednesday",
                    "Thursday",
                    "Friday",
                    "Saturday",
                    "Sunday",
                ],
                StringComparer.OrdinalIgnoreCase
            ),

            "AssetExitClearance" or "AssetExitClearanceItem" => new HashSet<string>(
                [
                    "Status",
                    "AssetStatus",
                    "ReturnDate",
                    "employeeId",
                    "exitId",
                    "assignmentId",
                    "clearanceId",
                ],
                StringComparer.OrdinalIgnoreCase
            ),
            "EmailTemplate" or "CompanyEmailTemplate" => new HashSet<string>(
                ["Code", "oldVersion", "newVersion", "versionId", "sourceVersionId"],
                StringComparer.OrdinalIgnoreCase
            ),
            "Job offer" or "Recruitment offer" => new HashSet<string>(
                [
                    "basicSalary",
                    "startDate",
                    "oldStatus",
                    "newStatus",
                    "status",
                    "companyId",
                    "offerId",
                    "VersionNo",
                ],
                StringComparer.OrdinalIgnoreCase
            ),
            "Course" or "CourseModule" or "CourseQuiz" or "QuizAttempt" or "CourseEnrollment" or "CourseCertificate" or "LearningNudge" => new HashSet<string>(
                [
                    "title", "courseTitle", "category", "audience", "targetAudience",
                    "isMandatory", "isPublished", "autoEnroll", "dueDays",
                    "modulesCount", "hasQuiz", "score", "passed", "passingScore",
                    "certificateNumber", "enrolledCount", "recipientEmployeeId",
                    "recipientName", "Status", "operation", "action", "companyId"
                ],
                StringComparer.OrdinalIgnoreCase
            ),
            "SharedCourse" => new HashSet<string>(
                [
                    "courseId", "title", "mode", "scope", "versionNo", "versionId",
                    "sourceVersionNo", "status", "action", "changeNote",
                    "learnerCount", "preAssignedEnrolledCount"
                ],
                StringComparer.OrdinalIgnoreCase
            ),
            _ => new HashSet<string>(
                [
                    "Status",
                    "IsActive",
                    "Code",
                    "PositionId",
                    "DepartmentId",
                    "BranchId",
                    "JobGradeId",
                    "SuperiorId",
                    "Version",
                    "VersionNo",
                    "stepCount",
                    "ReviewerUserId",
                    "AlternateUserId",
                    "employeeId",
                    "applicationId",
                    "offerId",
                    "recordId",
                    "companyId",
                    "roleId",
                    "revision",
                    "stage",
                    "oldStatus",
                    "newStatus",
                    "IsConfigured",
                ],
                StringComparer.OrdinalIgnoreCase
            ),
        };
        return allowed.Contains(field);
    }

    public static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "—";
        // Also guard unexpected secrets in otherwise permitted textual values. Unknown payloads never render.
        if (
            value.Length > 180
            || Regex.IsMatch(
                value,
                @"(?i)password|token|secret|bearer|https?://|resetpassword|[\r\n<>]"
            )
        )
            return Loc.T("Restricted");
        return value.Trim();
    }

    public static AuditTrailRow Render(
        AuditLog log,
        TimeZoneInfo zone,
        string? actorName,
        bool sensitive
    )
    {
        var action = log.ActionTypeId switch
        {
            158 => Loc.T("Created"),
            159 => Loc.T("Updated"),
            160 => Loc.T("Deleted"),
            _ => Loc.T("Not recorded"),
        };
        var outcome = Loc.T("Not recorded");
        var actor = log.UserId is { } user
            ? (
                string.IsNullOrWhiteSpace(actorName)
                    ? Loc.T("User #{0}", user)
                    : Loc.T("{0} · User #{1}", Clean(actorName), user)
            )
            : Loc.T("Not recorded");
        var changes = new List<AuditTrailChange>();
        string? targetLabel = null;
        var note = sensitive
            ? Loc.T("No permitted change details were recorded.")
            : Loc.T("Sensitive change details require View sensitive permission.");
        if (log.MetadataJson?.Length <= 131072)
        {
            try
            {
                using var document = JsonDocument.Parse(log.MetadataJson ?? "{}");
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new JsonException();
                if (
                    !log.UserId.HasValue
                    && Get(root, "candidateAction") is { ValueKind: JsonValueKind.True }
                )
                    actor = Loc.T("Candidate (no authenticated staff account)");
                if (
                    log.EntityType is "EmailTemplate" or "CompanyEmailTemplate"
                    && Get(root, "operation") is { ValueKind: JsonValueKind.String } operation
                )
                    action = operation.GetString() switch
                    {
                        "draft" => Loc.T("Draft saved"),
                        "publish" => Loc.T("Published"),
                        "restore" => Loc.T("Default copied to draft"),
                        "rollback" => Loc.T("Revision copied to draft"),
                        "test" => Loc.T("Test requested"),
                        "customize" => Loc.T("Company draft created"),
                        "revert" => Loc.T("Reverted to global"),
                        _ => action,
                    };
                if (Get(root, "action") is { ValueKind: JsonValueKind.String } a)
                    action = a.GetString() switch
                    {
                        "archive" => Loc.T("Archived"),
                        "restore" => Loc.T("Restored"),
                        "create" => Loc.T("Created"),
                        "edit" when log.EntityType == "Asset" => Loc.T("Updated"),
                        "edit" => Loc.T("Updated Syllabus"),
                        "publish" => Loc.T("Published"),
                        "unpublish" => Loc.T("Unpublished to Draft"),
                        "assign" when log.EntityType == "Asset" => Loc.T("Asset assigned"),
                        "return" when log.EntityType == "Asset" => Loc.T("Asset returned"),
                        "assign" => Loc.T("Audience Assigned"),
                        "enroll" => Loc.T("Enrolled"),
                        "certificate_issued" => Loc.T("Certificate Issued"),
                        "quiz_failed" => Loc.T("Quiz Failed"),
                        "recertify" => Loc.T("Recertification Activated"),
                        "nudge" => Loc.T("Reminder Sent"),
                        "pre_manage_audience" => Loc.T("Audience"),
                        "reset_draft_audience_plan" => Loc.T("Audience"),
                        "discard_draft_version" => Loc.T("Discarded"),
                        _ => action,
                    };
                if (log.EntityType == "SharedCourse" && action == (log.ActionTypeId switch { 158 => Loc.T("Created"), 159 => Loc.T("Updated"), 160 => Loc.T("Deleted"), _ => Loc.T("Not recorded") }))
                {
                    var st = Get(root, "status") is { ValueKind: JsonValueKind.String } stEl ? stEl.GetString() : null;
                    if (string.Equals(st, "Published", StringComparison.OrdinalIgnoreCase)) action = Loc.T("Published");
                    else if (string.Equals(st, "PendingApproval", StringComparison.OrdinalIgnoreCase)) action = Loc.T("Submitted");
                    else if (string.Equals(st, "Retired", StringComparison.OrdinalIgnoreCase)) action = Loc.T("Retired");
                    else if (log.ActionTypeId == 158 && Get(root, "sourceVersionNo") is not null) action = Loc.T("New Draft");
                    else if (Get(root, "scope") is not null && log.ActionTypeId == 159) action = Loc.T("Audience");
                }
                if (log.EntityType == "AppraisalGoal" && Get(root, "operation") is { ValueKind: JsonValueKind.String } goalOperation)
                    action = goalOperation.GetString() switch
                    {
                        "Create employee goal" or "Create objective draft" => Loc.T("Created"),
                        "Save employee goal" => Loc.T("Goal updated"),
                        "Save objective draft" => Loc.T("Draft saved"),
                        "Publish objective" => Loc.T("Published"),
                        "Objective progress" => Loc.T("Progress updated"),
                        "Recalculate site rollup" => Loc.T("Site rollup recalculated"),
                        "Remove goal from draft" => Loc.T("Removed from draft"),
                        "Archive corporate KPI" => Loc.T("Archived"),
                        _ => action,
                    };
                if (Get(root, "outcome") is { ValueKind: JsonValueKind.String } result)
                    outcome = result.GetString() switch
                    {
                        "Sent" or "AccountCreated_SetupSent" => Loc.T("Email handed to provider"),
                        "Failed" or "AccountCreated_SetupFailed" => Loc.T("Delivery failed"),
                        "NotEligible" or "AccountCreated_SetupNotEligible" => Loc.T("Not eligible"),
                        "RejectedOrFailed" => Loc.T("Rejected or failed"),
                        "Succeeded" => Loc.T("Succeeded"),
                        "Queued" => Loc.T("Queued (not confirmed delivered)"),
                        _ => Loc.T("Not recorded"),
                    };
                if (Get(root, "passed") is { ValueKind: JsonValueKind.True })
                    outcome = Loc.T("Passed");
                else if (Get(root, "passed") is { ValueKind: JsonValueKind.False })
                    outcome = Loc.T("Failed");
                if (log.EntityType == "AccessRight")
                {
                    action = Loc.T("Permissions updated");
                    if (sensitive)
                    {
                        var groupCode = Get(root, "groupCode");
                        var groupName = Get(root, "groupName");
                        if (groupCode is { ValueKind: JsonValueKind.String })
                            targetLabel = groupName is { ValueKind: JsonValueKind.String }
                                ? $"{Value(groupName)} ({Value(groupCode)})" : Value(groupCode);
                        ReadPermissionChanges(root, changes);
                        if (changes.Count > 0)
                            note = Loc.T("Only permitted recorded fields are shown. Missing values are not reconstructed; display is limited to 100 field changes.");
                    }
                }
                else if (sensitive)
                {
                    if (Get(root, "changes") is { ValueKind: JsonValueKind.Array } list)
                        foreach (var item in list.EnumerateArray().Take(100))
                            if (
                                item.ValueKind == JsonValueKind.Object
                                && Get(item, "field") is { ValueKind: JsonValueKind.String } field
                                && Permitted(log.EntityType, field.GetString() ?? "")
                            )
                                changes.Add(
                                    new(
                                        FieldLabel(log.EntityType, field.GetString()!),
                                        Value(Get(item, "oldValue")),
                                        Value(Get(item, "newValue"))
                                    )
                                );
                    var employeeEvent = EmployeeAuditDetails.IsEmployeeEvent(log.EntityType);
                    var before = log.EntityType == "AppraisalCycle" && log.ActionTypeId == 158
                        ? null
                        : Get(root, "before");
                    var after = Get(root, "after");
                    if (after is { ValueKind: JsonValueKind.Object } snapshot)
                        foreach (
                            var property in snapshot
                                .EnumerateObject()
                                .Where(p => Permitted(log.EntityType, p.Name))
                                .Take(30)
                        )
                        {
                            var previous = before is { ValueKind: JsonValueKind.Object } b
                                ? Get(b, property.Name)
                                : null;
                            if ((employeeEvent || AppraisalFields(log.EntityType) != null) && !HasRecordedChange(previous, property.Value))
                                continue;
                            changes.Add(new(FieldLabel(log.EntityType, property.Name), Value(previous), Value(property.Value)));
                        }
                    if (employeeEvent)
                    {
                        // Older events may contain an after value or just the names of private fields.
                        if (after is null && changes.Count == 0 && EmployeeAuditDetails.Fields(log.EntityType) is { } employeeFields)
                            foreach (var property in root.EnumerateObject().Where(p => employeeFields.ContainsKey(p.Name)).Take(30))
                                changes.Add(new(FieldLabel(log.EntityType, property.Name), "—", Value(property.Value)));

                        if (Get(root, "changedFields") is { ValueKind: JsonValueKind.Array } privateFields)
                            foreach (var field in privateFields.EnumerateArray().Take(30))
                                if (field.ValueKind == JsonValueKind.String
                                    && EmployeeAuditDetails.PrivateFieldLabel(field.GetString()!) is { } privateLabel)
                                    changes.Add(new(Loc.T(privateLabel), Loc.T("Restricted"), Loc.T("Restricted")));
                    }
                    else
                    {
                        foreach (var property in root.EnumerateObject()
                            .Where(p => ScalarFields.Contains(p.Name) && Permitted(log.EntityType, p.Name)).Take(30))
                            changes.Add(new(property.Name, "—", Value(property.Value)));
                    }
                    if (changes.Count > 100)
                        changes.RemoveRange(100, changes.Count - 100);
                    if (changes.Count > 0)
                        note =
                            Loc.T("Only permitted recorded fields are shown. Missing values are not reconstructed; display is limited to 100 field changes.");
                }
            }
            catch (JsonException)
            {
                note = Loc.T("Details unavailable: legacy metadata is invalid.");
            }
        }
        else
            note = Loc.T("Details unavailable: metadata is missing or exceeds the display limit.");
        var group = string.IsNullOrWhiteSpace(log.RequestId)
            ? Loc.T("Not recorded")
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(log.RequestId)))[..12];
        return new(
            log.Id,
            log.EntityType,
            log.EntityId,
            TimeZoneInfo.ConvertTime(log.CreatedAt, zone),
            actor,
            log.UserId,
            action,
            log.ActionTypeId,
            outcome,
            group,
            changes,
            note
        )
        {
            ActorLabel = log.UserId.HasValue && !string.IsNullOrWhiteSpace(actorName) ? Clean(actorName) : actor,
            TargetLabel = targetLabel
        };
    }

    private static void ReadPermissionChanges(JsonElement root, List<AuditTrailChange> changes)
    {
        if (Get(root, "permissionChanges") is { ValueKind: JsonValueKind.Array } structured)
        {
            foreach (var item in structured.EnumerateArray().Take(100))
            {
                var before = Get(item, "oldValue");
                var after = Get(item, "newValue");
                if (Get(item, "field") is { ValueKind: JsonValueKind.String } field &&
                    IsPermissionValue(before) && IsPermissionValue(after))
                    changes.Add(new(Clean(field.GetString()), PermissionValue(before), PermissionValue(after)));
            }
            return;
        }

        // Older AccessRight events stored a bounded list of module/action summaries.
        if (Get(root, "changes") is not { ValueKind: JsonValueKind.Array } legacy) return;
        foreach (var item in legacy.EnumerateArray().Take(100))
        {
            if (item.ValueKind != JsonValueKind.String) continue;
            var parts = item.GetString()!.Split(": ", 2, StringSplitOptions.None);
            if (parts.Length != 2 || !Regex.IsMatch(parts[0], @"^[a-zA-Z0-9_.-]+(?: action [a-zA-Z0-9_.-]+)?$")) continue;
            var values = parts[1].Split(" -> ", 2, StringSplitOptions.None);
            if (values.Length == 2 && values.All(IsLegacyPermissionValue))
                changes.Add(new(parts[0], values[0], values[1]));
        }
    }

    private static bool IsLegacyPermissionValue(string value) =>
        value is "none" or "granted" or "revoked" ||
        value.Split('+').All(flag => flag is "view" or "create" or "edit" or "delete" or "approve" or "export" or "sensitive");

    private static bool IsPermissionValue(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False };

    private static string PermissionValue(JsonElement? value) => value?.ValueKind switch
    {
        JsonValueKind.True => Loc.T("Granted"),
        JsonValueKind.False => Loc.T("Not granted"),
        _ => Loc.T("No explicit grant")
    };

    private static string Value(JsonElement? value) =>
        value is null
            ? "—"
            : value.Value.ValueKind switch
            {
                JsonValueKind.Number => value.Value.TryGetDecimal(out var number)
                    ? number.ToString(CultureInfo.InvariantCulture)
                    : Loc.T("Unavailable"),
                JsonValueKind.True => Loc.T("Yes"),
                JsonValueKind.False => Loc.T("No"),
                JsonValueKind.String => Clean(value.Value.GetString()),
                _ => "—",
            };

    private static JsonElement? Get(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object
            ? value
                .EnumerateObject()
                .Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .Select(p => (JsonElement?)p.Value)
                .FirstOrDefault()
            : null;
}
