using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepSeedingTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly SubStepTemplateService _tpl;

    public SubStepSeedingTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-seed-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _wf = new WorkflowService(_db);
        var storageOpts = Microsoft.Extensions.Options.Options.Create(new AttachmentStorageOptions { RootPath = Path.Combine(Path.GetTempPath(), $"edc-seed-{Guid.NewGuid():N}") });
        _tpl = new SubStepTemplateService(_db, storageOpts);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
    }

    private async Task<LenderClient> NewLender(bool startUat)
    {
        return await _wf.CreateLenderAsync("Acme",
            $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: startUat);
    }

    [Fact]
    public async Task Run_seeds_sub_steps_from_matching_template()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "Verify marketplace approval", OwnerRole.MortgageLaw);
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "Confirm Encompass UAT activated", OwnerRole.LenderAdmin);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        var subs = await _db.SubSteps.Where(s => s.WorkflowStepId == step1.Id).OrderBy(s => s.SequenceNumber).ToListAsync();
        subs.Should().HaveCount(2);
        subs[0].DisplayName.Should().Be("Verify marketplace approval");
        subs[0].OwnerRole.Should().Be(OwnerRole.MortgageLaw);
        subs[1].DisplayName.Should().Be("Confirm Encompass UAT activated");
        subs[1].OwnerRole.Should().Be(OwnerRole.LenderAdmin);
    }

    [Fact]
    public async Task Run_skips_steps_with_no_matching_template()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "only one", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);

        var step2 = run.Steps.Single(s => s.TemplateStepKey == "await_credentials");
        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step2.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Run_ignores_templates_for_other_env()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.Production, "prod-only", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step1.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Seeded_sub_step_inherits_owner_when_template_item_has_null()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "inherit-me", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        var sub = await _db.SubSteps.SingleAsync(s => s.WorkflowStepId == step1.Id);
        sub.OwnerRole.Should().Be(step1.OwnerRole);
    }

    [Fact]
    public async Task Seeded_sub_step_uses_template_owner_when_specified()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "override-me", OwnerRole.ICEEncompass);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        var sub = await _db.SubSteps.SingleAsync(s => s.WorkflowStepId == step1.Id);
        sub.OwnerRole.Should().Be(OwnerRole.ICEEncompass);
    }

    [Fact]
    public async Task Sub_step_sequence_restarts_at_1_per_parent_step()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "a1", null);
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "a2", null);
        await _tpl.AddItemAsync("await_credentials", EnvironmentType.UAT, "b1", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");
        var step2 = run.Steps.Single(s => s.TemplateStepKey == "await_credentials");

        var sub1 = await _db.SubSteps.Where(s => s.WorkflowStepId == step1.Id).OrderBy(s => s.SequenceNumber).ToListAsync();
        var sub2 = await _db.SubSteps.Where(s => s.WorkflowStepId == step2.Id).OrderBy(s => s.SequenceNumber).ToListAsync();

        sub1.Select(s => s.SequenceNumber).Should().Equal(1, 2);
        sub2.Select(s => s.SequenceNumber).Should().Equal(1);
    }

    [Fact]
    public async Task Empty_template_seeds_no_sub_steps()
    {
        await _tpl.GetOrCreateAsync("request_credentials", EnvironmentType.UAT);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step1.Id)).Should().BeFalse();
    }
}
