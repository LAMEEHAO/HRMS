using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HQHRMS.Migrations
{
    /// <inheritdoc />
    public partial class CreatePayrollSettingsTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayrollSettings");

            migrationBuilder.CreateTable(
                name: "PayrollSetup",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IncompleteMonthBasis = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IncompleteMonthFixedDays = table.Column<int>(type: "int", nullable: true),
                    NormalHoursPerDay = table.Column<int>(type: "int", nullable: true),
                    OrdinaryRateBasis = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    OrdinaryRateFixedDays = table.Column<int>(type: "int", nullable: true),
                    OtEpfApplicable = table.Column<bool>(type: "bit", nullable: true),
                    OtEligibleWage = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    OtPcbApplicable = table.Column<bool>(type: "bit", nullable: true),
                    OtRateNormalDay = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    OtRatePublicHoliday = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    OtRateRestDay = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    PublicHolidayWorkedDays = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    RestDayFullDayFactor = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    RestDayHalfDayFactor = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    UnpaidLeaveBasis = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UnpaidLeaveFixedDays = table.Column<int>(type: "int", nullable: true),
                    LastUpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastUpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollSetup", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayrollSetup");

            migrationBuilder.CreateTable(
                name: "PayrollSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BankAccountName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BankAccountNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    BankFileFormat = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    BankName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CompanyName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CompanyRegistrationNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    EisEnabled = table.Column<bool>(type: "bit", nullable: false),
                    EpfEnabled = table.Column<bool>(type: "bit", nullable: false),
                    PayDay = table.Column<int>(type: "int", nullable: false),
                    PayrollCutoffDay = table.Column<int>(type: "int", nullable: false),
                    PayrollFrequency = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PcbEnabled = table.Column<bool>(type: "bit", nullable: false),
                    SocsoEnabled = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollSettings", x => x.Id);
                });
        }
    }
}
