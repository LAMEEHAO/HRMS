using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HQHRMS.Migrations
{
    /// <inheritdoc />
    public partial class AddLeaveType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CarryForwardAllowed",
                table: "LeaveTypes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxCarryForwardDays",
                table: "LeaveTypes",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CarryForwardAllowed",
                table: "LeaveTypes");

            migrationBuilder.DropColumn(
                name: "MaxCarryForwardDays",
                table: "LeaveTypes");
        }
    }
}
