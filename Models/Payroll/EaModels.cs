using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HrmsLogin.Models;

/// <summary>Life cycle of one employee's EA form (C.P.8A) for one tax year.</summary>
public static class EaStatementStatus
{
    /// <summary>Generated from payroll; still open for the approver to review and correct.</summary>
    public const string Draft = "Draft";

    /// <summary>Verified by an approver. Locked: no edits unless it is reopened.</summary>
    public const string Confirmed = "Confirmed";

    /// <summary>Released to the employee (visible on My EA Form).</summary>
    public const string Issued = "Issued";

    /// <summary>Replaced by a newer version after a correction to an issued form.</summary>
    public const string Superseded = "Superseded";
}

/// <summary>
/// One EA form. Every box of the form is a column so the approver can correct it by hand.
/// Identity and statutory numbers are stored encrypted (same protector as the employee profile).
/// </summary>
public class EaStatement
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long EmployeeId { get; set; }
    public int TaxYear { get; set; }
    public int Version { get; set; } = 1;
    public string SerialNo { get; set; } = string.Empty;
    public string Status { get; set; } = EaStatementStatus.Draft;

    // ---- Part A: particulars of employee ----
    public string EmployeeName { get; set; } = string.Empty;
    public string? JobDesignation { get; set; }
    public string? StaffNo { get; set; }
    public byte[]? EncIcNo { get; set; }
    public byte[]? EncPassportNo { get; set; }
    public byte[]? EncEpfNo { get; set; }
    public byte[]? EncSocsoNo { get; set; }
    public byte[]? EncEmployeeTin { get; set; }
    public int ChildrenQualified { get; set; }
    public DateOnly? EmploymentStart { get; set; }
    public DateOnly? EmploymentEnd { get; set; }

    // ---- Part B: employment income, benefits and living accommodation ----
    public decimal B1aSalary { get; set; }
    public decimal B1bBonus { get; set; }
    public decimal B1cAllowances { get; set; }
    public string? B1cDetails { get; set; }
    public decimal B1dTaxBorne { get; set; }
    public decimal B1eEsos { get; set; }
    public decimal B1fGratuity { get; set; }
    public string? B1fPeriod { get; set; }
    public decimal B2Arrears { get; set; }
    public string? B2Type { get; set; }
    public decimal B3BenefitsInKind { get; set; }
    public string? B3Details { get; set; }
    public decimal B4Accommodation { get; set; }
    public string? B4Address { get; set; }
    public decimal B5Refund { get; set; }
    public decimal B6Compensation { get; set; }

    // ---- Part C: pension and others ----
    public decimal C1Pension { get; set; }
    public decimal C2Annuities { get; set; }

    // ---- Part D: total deduction ----
    public decimal D1Mtd { get; set; }
    public decimal D2Cp38 { get; set; }
    public decimal D3Zakat { get; set; }
    public decimal D4Donations { get; set; }
    public decimal D5aTp1Relief { get; set; }
    public decimal D5bTp1Zakat { get; set; }
    public decimal D6ChildRelief { get; set; }

    // ---- Part E: employee contributions ----
    public string? E1FundName { get; set; }
    public decimal E1Epf { get; set; }
    public decimal E2Socso { get; set; }

    // ---- Part F: tax exempt allowances / perquisites / gifts / benefits ----
    public decimal FExempt { get; set; }

    // ---- Employer block ----
    public string EmployerName { get; set; } = string.Empty;
    public string? EmployerAddress { get; set; }
    public string? EmployerPhone { get; set; }
    public string? EmployerTin { get; set; }
    public string? EmployerENo { get; set; }
    public string? OfficerName { get; set; }
    public string? OfficerDesignation { get; set; }
    public string? LhdnBranch { get; set; }

    // ---- Generation, review and issue tracking ----
    /// <summary>JSON of what the system computed (key -> value). Used to show "system value" and detect edits.</summary>
    public string? AutoSnapshotJson { get; set; }

    /// <summary>Hash of the system-computed values, used to notice payroll changing after confirmation.</summary>
    public string? SourceHash { get; set; }

    /// <summary>True when payroll data changed after this form was confirmed/issued.</summary>
    public bool SourceChanged { get; set; }

    /// <summary>Comma separated field keys the approver has changed by hand (kept when payroll is regenerated).</summary>
    public string? EditedFields { get; set; }

    /// <summary>Notes from the generator (one per line) that the approver should look at.</summary>
    public string? GenerationNotes { get; set; }

    /// <summary>Reference total of PayrollItem.TaxablePay for the year, for reconciliation.</summary>
    public decimal RefTaxablePay { get; set; }

    /// <summary>Reference total of the PCB ledger (EmployeePcbHistory.MtdPaid) for the year.</summary>
    public decimal RefPcbHistory { get; set; }

    /// <summary>Number of payroll months included.</summary>
    public int PayrollMonths { get; set; }

    public DateTime GeneratedAt { get; set; } = DateTime.Now;
    public string? GeneratedBy { get; set; }
    public DateTime? LastEditedAt { get; set; }
    public string? LastEditedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? VerifiedBy { get; set; }
    public DateTime? IssuedAt { get; set; }
    public string? IssuedBy { get; set; }

    [NotMapped]
    public decimal TotalIncome =>
        B1aSalary + B1bBonus + B1cAllowances + B1dTaxBorne + B1eEsos + B1fGratuity
        + B2Arrears + B3BenefitsInKind + B4Accommodation + B5Refund + B6Compensation
        + C1Pension + C2Annuities;
}

/// <summary>Every generation, edit, confirmation and issue of an EA form.</summary>
public class EaStatementAudit
{
    public long Id { get; set; }
    public long StatementId { get; set; }
    public EaStatement? Statement { get; set; }

    /// <summary>Generated, Regenerated, Edited, Reverted, Confirmed, Reopened, Issued, Revised.</summary>
    public string Action { get; set; } = string.Empty;

    public string? FieldKey { get; set; }
    public string? FieldLabel { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Reason { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; } = DateTime.Now;
}

/// <summary>Employer details printed on every EA form of a company.</summary>
public class EaEmployerSettings
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string? EmployerTin { get; set; }
    public string? EmployerENo { get; set; }
    public string? OfficerName { get; set; }
    public string? OfficerDesignation { get; set; }
    public string? LhdnBranch { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>
/// Register in HrmsDbContext.OnModelCreating with
/// <c>modelBuilder.ApplyConfiguration(new EaStatementConfiguration()); ...</c> (see EA_INTEGRATION.md).
/// </summary>
public sealed class EaStatementConfiguration : IEntityTypeConfiguration<EaStatement>
{
    public void Configure(EntityTypeBuilder<EaStatement> b)
    {
        b.ToTable("EaStatements");
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.TaxYear, x.Version }).IsUnique();
        b.HasIndex(x => new { x.CompanyId, x.TaxYear, x.Status });
        b.Property(x => x.SerialNo).HasMaxLength(40);
        b.Property(x => x.Status).HasMaxLength(20);
        b.Property(x => x.EmployeeName).HasMaxLength(200);
        b.Property(x => x.JobDesignation).HasMaxLength(200);
        b.Property(x => x.StaffNo).HasMaxLength(60);
        b.Property(x => x.B1cDetails).HasMaxLength(1000);
        b.Property(x => x.B1fPeriod).HasMaxLength(200);
        b.Property(x => x.B2Type).HasMaxLength(500);
        b.Property(x => x.B3Details).HasMaxLength(1000);
        b.Property(x => x.B4Address).HasMaxLength(500);
        b.Property(x => x.E1FundName).HasMaxLength(200);
        b.Property(x => x.EmployerName).HasMaxLength(200);
        b.Property(x => x.EmployerAddress).HasMaxLength(500);
        b.Property(x => x.EmployerPhone).HasMaxLength(60);
        b.Property(x => x.EmployerTin).HasMaxLength(60);
        b.Property(x => x.EmployerENo).HasMaxLength(60);
        b.Property(x => x.OfficerName).HasMaxLength(200);
        b.Property(x => x.OfficerDesignation).HasMaxLength(200);
        b.Property(x => x.LhdnBranch).HasMaxLength(100);
        b.Property(x => x.SourceHash).HasMaxLength(100);
        b.Property(x => x.EditedFields).HasMaxLength(2000);
        foreach (var amount in new[]
                 {
                     nameof(EaStatement.B1aSalary), nameof(EaStatement.B1bBonus), nameof(EaStatement.B1cAllowances),
                     nameof(EaStatement.B1dTaxBorne), nameof(EaStatement.B1eEsos), nameof(EaStatement.B1fGratuity),
                     nameof(EaStatement.B2Arrears), nameof(EaStatement.B3BenefitsInKind), nameof(EaStatement.B4Accommodation),
                     nameof(EaStatement.B5Refund), nameof(EaStatement.B6Compensation), nameof(EaStatement.C1Pension),
                     nameof(EaStatement.C2Annuities), nameof(EaStatement.D1Mtd), nameof(EaStatement.D2Cp38),
                     nameof(EaStatement.D3Zakat), nameof(EaStatement.D4Donations), nameof(EaStatement.D5aTp1Relief),
                     nameof(EaStatement.D5bTp1Zakat), nameof(EaStatement.D6ChildRelief), nameof(EaStatement.E1Epf),
                     nameof(EaStatement.E2Socso), nameof(EaStatement.FExempt), nameof(EaStatement.RefTaxablePay),
                     nameof(EaStatement.RefPcbHistory),
                 })
            b.Property(amount).HasColumnType("decimal(18,2)");
        b.Ignore(x => x.TotalIncome);
    }
}

public sealed class EaStatementAuditConfiguration : IEntityTypeConfiguration<EaStatementAudit>
{
    public void Configure(EntityTypeBuilder<EaStatementAudit> b)
    {
        b.ToTable("EaStatementAudits");
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.StatementId);
        b.HasOne(x => x.Statement).WithMany().HasForeignKey(x => x.StatementId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.Action).HasMaxLength(30);
        b.Property(x => x.FieldKey).HasMaxLength(60);
        b.Property(x => x.FieldLabel).HasMaxLength(150);
        b.Property(x => x.OldValue).HasMaxLength(1000);
        b.Property(x => x.NewValue).HasMaxLength(1000);
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.ChangedBy).HasMaxLength(200);
    }
}

public sealed class EaEmployerSettingsConfiguration : IEntityTypeConfiguration<EaEmployerSettings>
{
    public void Configure(EntityTypeBuilder<EaEmployerSettings> b)
    {
        b.ToTable("EaEmployerSettings");
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.CompanyId).IsUnique();
        b.Property(x => x.EmployerTin).HasMaxLength(60);
        b.Property(x => x.EmployerENo).HasMaxLength(60);
        b.Property(x => x.OfficerName).HasMaxLength(200);
        b.Property(x => x.OfficerDesignation).HasMaxLength(200);
        b.Property(x => x.LhdnBranch).HasMaxLength(100);
        b.Property(x => x.UpdatedBy).HasMaxLength(200);
    }
}
