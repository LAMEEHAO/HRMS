namespace HrmsLogin.Services;

/// <summary>Authoritative stage gate; record scope, named permissions and independence are checked separately.</summary>
public static class AppraisalTransitions
{
    private static readonly IReadOnlyDictionary<string, string[]> States = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["submit-goals"] = ["GOAL_DRAFT"],
        ["agree-goals"] = ["GOALS_PENDING"],
        ["return-goals"] = ["GOALS_PENDING"],
        ["submit-self"] = ["SELF_ASSESSMENT"],
        ["submit-manager"] = ["MANAGER_REVIEW"],
        ["finalize"] = ["HR_REVIEW"],
        ["acknowledge"] = ["FINALIZED"],
        ["return-self"] = ["MANAGER_REVIEW", "HR_REVIEW"],
        ["return-manager"] = ["HR_REVIEW"],
        ["reopen"] = ["FINALIZED", "ACKNOWLEDGED"],
        ["change-goals"] = ["GOALS_PENDING", "SELF_ASSESSMENT", "MANAGER_REVIEW", "HR_REVIEW"],
        ["reassign"] = ["GOAL_DRAFT", "GOALS_PENDING", "SELF_ASSESSMENT", "MANAGER_REVIEW", "HR_REVIEW"],
        ["cancel"] = ["GOAL_DRAFT", "GOALS_PENDING", "SELF_ASSESSMENT", "MANAGER_REVIEW", "HR_REVIEW"],
        ["private-note"] = ["GOAL_DRAFT", "GOALS_PENDING", "SELF_ASSESSMENT", "MANAGER_REVIEW", "HR_REVIEW"]
    };
    public static bool Allows(string operation, string state) => States.TryGetValue(operation, out var allowed) && allowed.Contains(state, StringComparer.Ordinal);
}
