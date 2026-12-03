using HrmsLogin.Services;

namespace HrmsLogin.Models;

public sealed record LearningAuditAreaOption(string Value, string Label);

public sealed record LearningAuditTrailView(
    AuditTrailResult Result,
    AuditTrailFilter Filter,
    string? FilterError,
    string AreaPlaceholder,
    IReadOnlyList<LearningAuditAreaOption> AreaOptions,
    Func<int, bool, string?, string?, DateOnly?, bool?, string?, string> BuildLink,
    IReadOnlyDictionary<string, string>? HiddenFields = null,
    IReadOnlyDictionary<long, string>? RowTargetLabels = null,
    string? ActiveAreaLabel = null
);
