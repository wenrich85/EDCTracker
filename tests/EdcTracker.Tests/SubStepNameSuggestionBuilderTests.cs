using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepNameSuggestionBuilderTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly SubStepTemplateService _tplSvc;

    public SubStepNameSuggestionBuilderTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-sgst-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _wf = new WorkflowService(_db);
        var storageRoot = Path.Combine(Path.GetTempPath(), $"edc-sgst-art-{Guid.NewGuid():N}");
        Directory.CreateDirectory(storageRoot);
        _tplSvc = new SubStepTemplateService(_db, Options.Create(new AttachmentStorageOptions { RootPath = storageRoot, MaxBytes = 10_000_000 }));
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
    }

    private async Task<WorkflowStep> SeedFirstStep(string lenderName = "Acme")
    {
        var lender = await _wf.CreateLenderAsync(lenderName, $"{lenderName.ToLower()}-{Guid.NewGuid():N}"[..14], "Dana", $"dana@{lenderName.ToLower()}.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        return run.Steps.OrderBy(s => s.SequenceNumber).First();
    }

    [Fact]
    public async Task Suggestions_include_historical_subStep_names_from_other_runs_with_same_step_key()
    {
        var stepA = await SeedFirstStep("Acme");
        var stepB = await SeedFirstStep("Bravo");
        stepA.TemplateStepKey.Should().Be(stepB.TemplateStepKey); // sanity — same step in two runs

        await _wf.AddSubStepAsync(stepA.Id, "Send marketplace request");
        await _wf.AddSubStepAsync(stepA.Id, "Confirm receipt");

        var result = await SubStepNameSuggestionBuilder.BuildAsync(_db, stepB.Id, stepB.TemplateStepKey, EnvironmentType.UAT, Array.Empty<string>());

        result.Should().Contain("Send marketplace request");
        result.Should().Contain("Confirm receipt");
    }

    [Fact]
    public async Task Suggestions_exclude_names_already_present_in_the_current_step()
    {
        var stepA = await SeedFirstStep("Acme");
        var stepB = await SeedFirstStep("Bravo");
        await _wf.AddSubStepAsync(stepA.Id, "Confirm receipt");

        // Pretend the current step already has a "Confirm receipt" sub-step.
        var result = await SubStepNameSuggestionBuilder.BuildAsync(_db, stepB.Id, stepB.TemplateStepKey, EnvironmentType.UAT, new[] { "Confirm receipt" });

        result.Should().NotContain("Confirm receipt");
    }

    [Fact]
    public async Task Suggestions_exclude_names_from_the_current_step_even_if_used_historically()
    {
        var stepA = await SeedFirstStep("Acme");
        await _wf.AddSubStepAsync(stepA.Id, "Should not appear");

        // Call with stepA as the current step — its own sub-steps must NOT appear.
        var result = await SubStepNameSuggestionBuilder.BuildAsync(_db, stepA.Id, stepA.TemplateStepKey, EnvironmentType.UAT, Array.Empty<string>());

        result.Should().NotContain("Should not appear");
    }

    [Fact]
    public async Task Suggestions_include_names_from_sub_step_template_items_for_same_env_and_key()
    {
        var step = await SeedFirstStep("Acme");
        await _tplSvc.AddItemAsync(step.TemplateStepKey, EnvironmentType.UAT, "Item from template", OwnerRole.MortgageLaw);

        var result = await SubStepNameSuggestionBuilder.BuildAsync(_db, step.Id, step.TemplateStepKey, EnvironmentType.UAT, Array.Empty<string>());

        result.Should().Contain("Item from template");
    }

    [Fact]
    public async Task Suggestions_rank_more_frequent_names_higher()
    {
        var stepA = await SeedFirstStep("Acme");
        var stepB = await SeedFirstStep("Bravo");
        var stepC = await SeedFirstStep("Charlie");
        // "Common" used in two prior runs; "Rare" used once.
        await _wf.AddSubStepAsync(stepA.Id, "Common name");
        await _wf.AddSubStepAsync(stepB.Id, "Common name");
        await _wf.AddSubStepAsync(stepB.Id, "Rare name");

        var result = await SubStepNameSuggestionBuilder.BuildAsync(_db, stepC.Id, stepC.TemplateStepKey, EnvironmentType.UAT, Array.Empty<string>());

        var commonIdx = result.ToList().IndexOf("Common name");
        var rareIdx = result.ToList().IndexOf("Rare name");
        commonIdx.Should().BeGreaterOrEqualTo(0);
        rareIdx.Should().BeGreaterOrEqualTo(0);
        commonIdx.Should().BeLessThan(rareIdx);
    }

    [Fact]
    public async Task Suggestions_dedupe_case_insensitively()
    {
        var stepA = await SeedFirstStep("Acme");
        var stepB = await SeedFirstStep("Bravo");
        await _wf.AddSubStepAsync(stepA.Id, "Confirm Receipt");
        await _wf.AddSubStepAsync(stepB.Id, "confirm receipt"); // wait — stepB sub-step is in the current step

        // Use a third step as current
        var stepC = await SeedFirstStep("Charlie");
        var result = await SubStepNameSuggestionBuilder.BuildAsync(_db, stepC.Id, stepC.TemplateStepKey, EnvironmentType.UAT, Array.Empty<string>());

        // Both spellings collapse to one suggestion.
        var matches = result.Count(r => string.Equals(r, "Confirm Receipt", StringComparison.OrdinalIgnoreCase));
        matches.Should().Be(1);
    }

    [Fact]
    public async Task Suggestions_are_capped_at_MaxSuggestions()
    {
        // Generate more than MaxSuggestions distinct names across multiple seed lenders.
        for (var i = 0; i < SubStepNameSuggestionBuilder.MaxSuggestions + 5; i++)
        {
            var step = await SeedFirstStep($"Lndr{i}");
            await _wf.AddSubStepAsync(step.Id, $"Unique sub-step {i}");
        }
        var current = await SeedFirstStep("Current");

        var result = await SubStepNameSuggestionBuilder.BuildAsync(_db, current.Id, current.TemplateStepKey, EnvironmentType.UAT, Array.Empty<string>());

        result.Count.Should().BeLessOrEqualTo(SubStepNameSuggestionBuilder.MaxSuggestions);
    }
}
