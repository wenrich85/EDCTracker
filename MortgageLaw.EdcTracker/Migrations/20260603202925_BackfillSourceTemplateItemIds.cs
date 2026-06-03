using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageLaw.EdcTracker.Migrations
{
    /// <inheritdoc />
    public partial class BackfillSourceTemplateItemIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // One-shot backfill for sub-steps that were seeded from templates before
            // SourceTemplateItemId existed (v1.2b feature). Matches by:
            //   1. Sub-step's parent step's TemplateStepKey
            //   2. Parent run's EnvironmentType
            //   3. Sub-step's DisplayName matches a template item's DisplayName
            // Manually-added sub-steps (not from a template) won't match anything and stay NULL.
            // Items with duplicate names within a template get the first match via LIMIT 1.
            migrationBuilder.Sql(@"
                UPDATE SubSteps
                SET SourceTemplateItemId = (
                    SELECT ti.Id
                    FROM SubStepTemplateItems ti
                    INNER JOIN SubStepTemplates t ON ti.SubStepTemplateId = t.Id
                    INNER JOIN Steps s ON s.Id = SubSteps.WorkflowStepId
                    INNER JOIN Runs r ON r.Id = s.OnboardingRunId
                    WHERE t.TemplateStepKey = s.TemplateStepKey
                      AND t.EnvironmentType = r.EnvironmentType
                      AND ti.DisplayName = SubSteps.DisplayName
                    LIMIT 1
                )
                WHERE SourceTemplateItemId IS NULL;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Backfill is intentionally non-reversible — we can't tell apart values
            // that came from this backfill vs. values set by seeding after the backfill.
        }
    }
}
