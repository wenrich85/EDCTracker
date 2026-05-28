using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageLaw.EdcTracker.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmailDrafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    OnboardingRunId = table.Column<Guid>(type: "TEXT", nullable: false),
                    WorkflowStepId = table.Column<Guid>(type: "TEXT", nullable: true),
                    TemplateKey = table.Column<string>(type: "TEXT", nullable: false),
                    Subject = table.Column<string>(type: "TEXT", nullable: false),
                    Body = table.Column<string>(type: "TEXT", nullable: false),
                    ToCsv = table.Column<string>(type: "TEXT", nullable: false),
                    CcCsv = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ApprovedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    DismissedUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailDrafts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailDrafts_Runs_OnboardingRunId",
                        column: x => x.OnboardingRunId,
                        principalTable: "Runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EmailDrafts_Steps_WorkflowStepId",
                        column: x => x.WorkflowStepId,
                        principalTable: "Steps",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmailDrafts_OnboardingRunId_CreatedUtc",
                table: "EmailDrafts",
                columns: new[] { "OnboardingRunId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_EmailDrafts_OnboardingRunId_Status",
                table: "EmailDrafts",
                columns: new[] { "OnboardingRunId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_EmailDrafts_WorkflowStepId",
                table: "EmailDrafts",
                column: "WorkflowStepId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmailDrafts");
        }
    }
}
