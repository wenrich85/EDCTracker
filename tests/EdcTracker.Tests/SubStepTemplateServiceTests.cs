using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepTemplateServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly SubStepTemplateService _svc;

    public SubStepTemplateServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-tpl-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        var storageOpts = Microsoft.Extensions.Options.Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _svc = new SubStepTemplateService(_db, storageOpts);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    [Fact]
    public async Task GetOrCreate_returns_existing_when_present()
    {
        var a = await _svc.GetOrCreateAsync("request_credentials", EnvironmentType.UAT);
        var b = await _svc.GetOrCreateAsync("request_credentials", EnvironmentType.UAT);
        b.Id.Should().Be(a.Id);
        (await _db.SubStepTemplates.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task GetOrCreate_creates_when_missing()
    {
        var t = await _svc.GetOrCreateAsync("await_credentials", EnvironmentType.Production);
        t.Id.Should().NotBe(Guid.Empty);
        t.TemplateStepKey.Should().Be("await_credentials");
        t.EnvironmentType.Should().Be(EnvironmentType.Production);
    }

    [Fact]
    public async Task AddItem_appends_with_next_sequence()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "first", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "second", OwnerRole.LenderAdmin);
        var third = await _svc.AddItemAsync("k", EnvironmentType.UAT, "third", null);

        third.SequenceNumber.Should().Be(3);
        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.SequenceNumber).Should().Equal(1, 2, 3);
        items.Select(i => i.DisplayName).Should().Equal("first", "second", "third");
    }

    [Fact]
    public async Task AddItem_lazily_creates_template()
    {
        (await _db.SubStepTemplates.AnyAsync()).Should().BeFalse();
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "first", null);
        (await _db.SubStepTemplates.CountAsync()).Should().Be(1);
        (await _db.SubStepTemplateItems.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task RenameItem_updates_name()
    {
        var item = await _svc.AddItemAsync("k", EnvironmentType.UAT, "Original", null);
        await _svc.RenameItemAsync(item.Id, "Renamed");
        var reloaded = await _db.SubStepTemplateItems.FindAsync(item.Id);
        reloaded!.DisplayName.Should().Be("Renamed");
    }

    [Fact]
    public async Task ReassignItem_supports_null_for_inherit()
    {
        var item = await _svc.AddItemAsync("k", EnvironmentType.UAT, "Item", OwnerRole.MortgageLaw);
        await _svc.ReassignItemAsync(item.Id, null);
        var reloaded = await _db.SubStepTemplateItems.FindAsync(item.Id);
        reloaded!.OwnerRole.Should().BeNull();
    }

    [Fact]
    public async Task MoveUp_swaps_with_prev()
    {
        var a = await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);

        await _svc.MoveItemUpAsync(b.Id);

        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.DisplayName).Should().Equal("b", "a");
        items.Select(i => i.SequenceNumber).Should().Equal(1, 2);
    }

    [Fact]
    public async Task MoveUp_throws_when_already_at_top()
    {
        var a = await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        var act = () => _svc.MoveItemUpAsync(a.Id);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*Already at top*");
    }

    [Fact]
    public async Task MoveDown_swaps_with_next()
    {
        var a = await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);

        await _svc.MoveItemDownAsync(a.Id);

        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.DisplayName).Should().Equal("b", "a");
    }

    [Fact]
    public async Task MoveDown_throws_when_already_at_bottom()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        var act = () => _svc.MoveItemDownAsync(b.Id);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*Already at bottom*");
    }

    [Fact]
    public async Task DeleteItem_leaves_sequence_gap()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "c", null);

        await _svc.DeleteItemAsync(b.Id);

        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.SequenceNumber).Should().Equal(1, 3);
        items.Select(i => i.DisplayName).Should().Equal("a", "c");
    }

    [Fact]
    public async Task DeleteTemplate_cascades_to_items()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        await _svc.DeleteTemplateAsync(template!.Id);
        (await _db.SubStepTemplates.AnyAsync()).Should().BeFalse();
        (await _db.SubStepTemplateItems.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ListSummaries_returns_28_entries_with_counts()
    {
        await _svc.AddItemAsync("request_credentials", EnvironmentType.UAT, "a", null);
        await _svc.AddItemAsync("request_credentials", EnvironmentType.UAT, "b", null);
        await _svc.AddItemAsync("transition_from_uat", EnvironmentType.Production, "p", null);

        var summaries = await _svc.ListSummariesAsync();
        summaries.Should().HaveCount(28);
        summaries.Single(s => s.TemplateStepKey == "request_credentials" && s.EnvironmentType == EnvironmentType.UAT).ItemCount.Should().Be(2);
        summaries.Single(s => s.TemplateStepKey == "transition_from_uat" && s.EnvironmentType == EnvironmentType.Production).ItemCount.Should().Be(1);
        summaries.Where(s => s.ItemCount == 0).Should().HaveCount(26);
    }

    [Fact]
    public async Task EditTemplateNotes_persists()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        await _svc.EditTemplateNotesAsync(template!.Id, "important note");
        var reloaded = await _db.SubStepTemplates.FindAsync(template.Id);
        reloaded!.Notes.Should().Be("important note");
    }
}
