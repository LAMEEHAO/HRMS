using HrmsLogin.Models;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentHistoryDisplayTests
{
    [Theory]
    [InlineData("READY_FOR_INTERVIEW", "Ready For Interview")]
    [InlineData("hr-save", "HR Save")]
    [InlineData("PENDING_APPROVAL", "Pending Approval")]
    [InlineData("", "Not recorded")]
    [InlineData(null, "Not recorded")]
    public void History_labels_are_readable_without_changing_stored_values(string? code,string expected)
        => Assert.Equal(expected,RecruitmentHistoryEntry.Label(code));

    [Theory]
    [InlineData("ACCEPTED", "positive")]
    [InlineData("APPROVED", "positive")]
    [InlineData("REJECTED", "negative")]
    [InlineData("CANCELLED", "negative")]
    [InlineData("PENDING_HR", "pending")]
    [InlineData("RETURNED", "pending")]
    [InlineData("SCHEDULED", "neutral")]
    [InlineData("unknown untrusted status", "neutral")]
    [InlineData(null, "neutral")]
    public void History_colours_use_a_fixed_safe_classification(string? status,string expected)
        => Assert.Equal(expected,new RecruitmentHistoryEntry("Event","Date"){ToStatus=status}.Tone);
}
