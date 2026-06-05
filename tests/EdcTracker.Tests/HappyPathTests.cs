using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class HappyPathTests
{
    private static AppDbContext NewDb(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"edc-test-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        DbSeeder.SeedAsync(db).GetAwaiter().GetResult();
        return db;
    }

    [Fact]
    public async Task Create_walk_uat_then_promote_to_production()
    {
        using var db = NewDb(out var path);
        var svc = new WorkflowService(db);

        var lender = await svc.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);

        var uat = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        uat.Status.Should().Be(RunStatus.InProgress);
        uat.Steps.Should().HaveCount(14);

        for (var guard = 0; guard < 20; guard++)
        {
            var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.Id == uat.Id);
            if (run.Status == RunStatus.Completed) break;
            var active = run.Steps.OrderBy(s => s.SequenceNumber)
                .First(s => s.Status is not StepStatus.Completed and not StepStatus.Skipped);
            await svc.AdvanceStepAsync(active.Id, StepStatus.Completed, null, null);
        }

        (await db.Runs.FirstAsync(r => r.Id == uat.Id)).Status.Should().Be(RunStatus.Completed);

        var prod = await svc.PromoteToProductionAsync(uat.Id);
        prod.EnvironmentType.Should().Be(EnvironmentType.Production);
        prod.ParentRunId.Should().Be(uat.Id);
        prod.Steps.Should().HaveCount(14);

        db.Dispose();
        try { File.Delete(path); } catch { /* best effort */ }
    }
}
