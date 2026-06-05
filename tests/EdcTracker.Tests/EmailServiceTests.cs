using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class EmailServiceTests
{
    private static AppDbContext NewDb(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"edc-email-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        DbSeeder.SeedAsync(db).GetAwaiter().GetResult();
        return db;
    }

    private static EmailService NewService(AppDbContext db) =>
        new(db, new JsonTemplateRegistry(), new HandlebarsTemplateRenderer());

    [Fact]
    public async Task Generate_walk_uat_then_generate_credentials_intro_and_approve()
    {
        using var db = NewDb(out var path);
        var wfsvc = new WorkflowService(db);
        var emailSvc = NewService(db);

        var lender = await wfsvc.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12],
            "Dana Lender", "dana@acme.test", startUat: true);
        var uat = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var firstStep = uat.Steps.OrderBy(s => s.SequenceNumber).First();

        var draft = await emailSvc.GenerateDraftAsync(uat.Id, firstStep.Id, "request_credentials_intro");
        draft.Status.Should().Be(DraftStatus.Draft);
        draft.ToCsv.Should().Be("dana@acme.test");
        draft.Subject.Should().Contain("Acme");
        draft.Body.Should().Contain("Dana");

        await emailSvc.EditAsync(draft.Id, "Edited subject", draft.Body, draft.ToCsv, "");
        var mailto = await emailSvc.ApproveAndBuildMailtoAsync(draft.Id);

        mailto.Should().StartWith("mailto:dana%40acme.test");
        mailto.Should().Contain("subject=Edited%20subject");

        var reloaded = await db.EmailDrafts.FindAsync(draft.Id);
        reloaded!.Status.Should().Be(DraftStatus.Approved);
        reloaded.ApprovedUtc.Should().NotBeNull();

        db.Dispose();
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Generate_throws_when_lender_has_no_primary_contact()
    {
        using var db = NewDb(out var path);
        var lender = LenderClient.Create("NoContacts", $"none-{Guid.NewGuid():N}"[..12]);
        db.Lenders.Add(lender);
        await db.SaveChangesAsync();

        var run = OnboardingRun.Create(lender.Id, EnvironmentType.UAT,
            (await db.Templates.FirstAsync(t => t.EnvironmentType == EnvironmentType.UAT)).Id, 1,
            new[] { ("k", "Step", OwnerRole.MortgageLaw) });
        run.Start();
        db.Runs.Add(run);
        await db.SaveChangesAsync();

        var emailSvc = NewService(db);
        var act = () => emailSvc.GenerateDraftAsync(run.Id, run.Steps.First().Id, "request_credentials_intro");
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*primary contact*");

        db.Dispose();
        try { File.Delete(path); } catch { }
    }
}
