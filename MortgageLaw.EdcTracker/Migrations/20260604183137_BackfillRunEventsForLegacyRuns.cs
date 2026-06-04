using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MortgageLaw.EdcTracker.Migrations
{
    /// <inheritdoc />
    public partial class BackfillRunEventsForLegacyRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // One-shot backfill for runs that existed before v1.3g started emitting RunEvents.
            // Synthesizes events from existing Runs columns (StartedUtc, CompletedUtc, ParentRunId, Status).
            // All NOT EXISTS guards make the inserts idempotent — re-running adds nothing.

            // RunStarted: every run with a StartedUtc that doesn't already have one.
            migrationBuilder.Sql(@"
                INSERT INTO RunEvents (OnboardingRunId, ActorType, EventType, PayloadJson, OccurredUtc)
                SELECT r.Id, 'User', 'RunStarted', '{""env"":""' || r.EnvironmentType || '""}', r.StartedUtc
                FROM Runs r
                WHERE r.StartedUtc IS NOT NULL
                  AND NOT EXISTS (
                    SELECT 1 FROM RunEvents e
                    WHERE e.OnboardingRunId = r.Id AND e.EventType = 'RunStarted'
                  );
            ");

            // RunCompleted: every Completed run with a CompletedUtc.
            migrationBuilder.Sql(@"
                INSERT INTO RunEvents (OnboardingRunId, ActorType, EventType, PayloadJson, OccurredUtc)
                SELECT r.Id, 'User', 'RunCompleted', '{}', r.CompletedUtc
                FROM Runs r
                WHERE r.CompletedUtc IS NOT NULL
                  AND r.Status = 'Completed'
                  AND NOT EXISTS (
                    SELECT 1 FROM RunEvents e
                    WHERE e.OnboardingRunId = r.Id AND e.EventType = 'RunCompleted'
                  );
            ");

            // RunCancelled: every Cancelled run with a CompletedUtc.
            migrationBuilder.Sql(@"
                INSERT INTO RunEvents (OnboardingRunId, ActorType, EventType, PayloadJson, OccurredUtc)
                SELECT r.Id, 'User', 'RunCancelled', '{}', r.CompletedUtc
                FROM Runs r
                WHERE r.CompletedUtc IS NOT NULL
                  AND r.Status = 'Cancelled'
                  AND NOT EXISTS (
                    SELECT 1 FROM RunEvents e
                    WHERE e.OnboardingRunId = r.Id AND e.EventType = 'RunCancelled'
                  );
            ");

            // RunPromoted: for each Production run with a ParentRunId, emit on the parent UAT.
            // We don't have the exact promotion time on the parent, so use the prod run's StartedUtc.
            migrationBuilder.Sql(@"
                INSERT INTO RunEvents (OnboardingRunId, ActorType, EventType, PayloadJson, OccurredUtc)
                SELECT r.ParentRunId, 'User', 'RunPromoted',
                       '{""prodRunId"":""' || r.Id || '""}',
                       COALESCE(r.StartedUtc, CURRENT_TIMESTAMP)
                FROM Runs r
                WHERE r.ParentRunId IS NOT NULL
                  AND NOT EXISTS (
                    SELECT 1 FROM RunEvents e
                    WHERE e.OnboardingRunId = r.ParentRunId AND e.EventType = 'RunPromoted'
                  );
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not reversible — we can't tell apart synthesized events from real ones after the fact.
        }
    }
}
