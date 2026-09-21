using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HQHRMS.Migrations
{
    /// <inheritdoc />
    public partial class AddColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "EisEmployeeMultiplier",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EisEmployeeRate",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EisEmployerMultiplier",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EisEmployerRate",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EisWageCeiling",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EpfEmployeeMultiplier",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EpfEmployeeRate",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EpfEmployerMultiplier",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EpfEmployerRateAboveThreshold",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EpfEmployerRateBelowThreshold",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EpfEmployerRateThreshold",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EpfPercentageCalculationThreshold",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PcbEpfReliefLimit",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PcbIndividualRelief",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PcbMinimumAmount",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PcbMultiplier",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PcbRoundingUnit",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "PcbSpecificationVersion",
                table: "PayrollSetup",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "SocsoEmployeeMultiplier",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SocsoEmployeeRate",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SocsoEmployerMultiplier",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SocsoEmployerRate",
                table: "PayrollSetup",
                type: "decimal(18,6)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SocsoWageCeiling",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WorkingDaysPerMonth",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WorkingHoursPerDay",
                table: "PayrollSetup",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "Companies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    RegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Companies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LeavePolicyRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaveTypeName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AnnualEntitlementDays = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: false),
                    MaxCarryForwardDays = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: false),
                    CarryForwardExpiryMonths = table.Column<int>(type: "int", nullable: false),
                    AllowHalfDay = table.Column<bool>(type: "bit", nullable: false),
                    AllowUnpaidIfExhausted = table.Column<bool>(type: "bit", nullable: false),
                    RequiresMedicalCertificate = table.Column<bool>(type: "bit", nullable: false),
                    McRequiredAfterDays = table.Column<int>(type: "int", nullable: false),
                    AllowedDuringProbation = table.Column<bool>(type: "bit", nullable: false),
                    CompanyId1 = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeavePolicyRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LeavePolicyRules_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeavePolicyRules_Companies_CompanyId1",
                        column: x => x.CompanyId1,
                        principalTable: "Companies",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PublicHolidays",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Date = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ApplicableState = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsPaid = table.Column<bool>(type: "bit", nullable: false),
                    IsRecurringYearly = table.Column<bool>(type: "bit", nullable: false),
                    CompanyId1 = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicHolidays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PublicHolidays_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PublicHolidays_Companies_CompanyId1",
                        column: x => x.CompanyId1,
                        principalTable: "Companies",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeavePolicyRules_CompanyId",
                table: "LeavePolicyRules",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_LeavePolicyRules_CompanyId1",
                table: "LeavePolicyRules",
                column: "CompanyId1");

            migrationBuilder.CreateIndex(
                name: "IX_PublicHolidays_CompanyId",
                table: "PublicHolidays",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_PublicHolidays_CompanyId1",
                table: "PublicHolidays",
                column: "CompanyId1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LeavePolicyRules");

            migrationBuilder.DropTable(
                name: "PublicHolidays");

            migrationBuilder.DropTable(
                name: "Companies");

            migrationBuilder.DropColumn(
                name: "EisEmployeeMultiplier",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EisEmployeeRate",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EisEmployerMultiplier",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EisEmployerRate",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EisWageCeiling",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EpfEmployeeMultiplier",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EpfEmployeeRate",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EpfEmployerMultiplier",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EpfEmployerRateAboveThreshold",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EpfEmployerRateBelowThreshold",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EpfEmployerRateThreshold",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "EpfPercentageCalculationThreshold",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "PcbEpfReliefLimit",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "PcbIndividualRelief",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "PcbMinimumAmount",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "PcbMultiplier",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "PcbRoundingUnit",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "PcbSpecificationVersion",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "SocsoEmployeeMultiplier",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "SocsoEmployeeRate",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "SocsoEmployerMultiplier",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "SocsoEmployerRate",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "SocsoWageCeiling",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "WorkingDaysPerMonth",
                table: "PayrollSetup");

            migrationBuilder.DropColumn(
                name: "WorkingHoursPerDay",
                table: "PayrollSetup");
        }
    }
}
