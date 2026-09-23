using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HrmsLogin.Migrations;

/// <summary>
/// Establishes the EF Core snapshot after the bigint conversion. The complete
/// live schema is installed by Database/002_BaselineSchema.sql; this migration
/// is intentionally empty so EF records a fresh baseline without recreating or
/// rewriting the existing HRMS tables.
/// </summary>
public partial class BigIntBaseline : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
