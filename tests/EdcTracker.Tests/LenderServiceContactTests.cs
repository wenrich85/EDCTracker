using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class LenderServiceContactTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly LenderService _svc;
    private readonly WorkflowService _wf;

    public LenderServiceContactTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-contact-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        var storageOpts = Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _svc = new LenderService(_db, storageOpts);
        _wf = new WorkflowService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    private async Task<LenderClient> SeedLender(string name = "Acme", string slug = "acme")
        => await _wf.CreateLenderAsync(name, slug, "Dana", "dana@acme.test", startUat: false);

    [Fact]
    public async Task AddContactAsync_persists_new_contact()
    {
        var lender = await SeedLender();
        await _svc.AddContactAsync(lender.Id, "Bob Brown", "bob@acme.test", ContactRole.TechContact, isPrimary: false);

        var contacts = await _db.Contacts.Where(c => c.LenderClientId == lender.Id).ToListAsync();
        contacts.Should().HaveCount(2);
        contacts.Single(c => c.Email == "bob@acme.test").Role.Should().Be(ContactRole.TechContact);
    }

    [Fact]
    public async Task AddContactAsync_with_isPrimary_demotes_existing_primary()
    {
        var lender = await SeedLender();
        await _svc.AddContactAsync(lender.Id, "Bob Brown", "bob@acme.test", ContactRole.TechContact, isPrimary: true);

        var contacts = await _db.Contacts.Where(c => c.LenderClientId == lender.Id).ToListAsync();
        contacts.Should().HaveCount(2);
        contacts.Count(c => c.IsPrimary).Should().Be(1);
        contacts.Single(c => c.IsPrimary).Email.Should().Be("bob@acme.test");
    }

    [Fact]
    public async Task RemoveContactAsync_removes_from_db()
    {
        var lender = await SeedLender();
        var added = await _db.Contacts.FirstAsync(c => c.LenderClientId == lender.Id);

        await _svc.RemoveContactAsync(lender.Id, added.Id);

        (await _db.Contacts.AnyAsync(c => c.Id == added.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task PromoteContactToPrimaryAsync_demotes_existing_and_promotes_target()
    {
        var lender = await SeedLender();
        await _svc.AddContactAsync(lender.Id, "Bob", "bob@acme.test", ContactRole.TechContact, isPrimary: false);
        var bob = await _db.Contacts.SingleAsync(c => c.LenderClientId == lender.Id && c.Email == "bob@acme.test");

        await _svc.PromoteContactToPrimaryAsync(lender.Id, bob.Id);

        var contacts = await _db.Contacts.Where(c => c.LenderClientId == lender.Id).ToListAsync();
        contacts.Count(c => c.IsPrimary).Should().Be(1);
        contacts.Single(c => c.IsPrimary).Email.Should().Be("bob@acme.test");
    }

    [Fact]
    public async Task ChangeContactEmailAsync_surfaces_friendly_message_on_collision()
    {
        var lender = await SeedLender();
        await _svc.AddContactAsync(lender.Id, "Bob", "bob@acme.test", ContactRole.TechContact, isPrimary: false);
        var bob = await _db.Contacts.SingleAsync(c => c.Email == "bob@acme.test");

        var act = () => _svc.ChangeContactEmailAsync(lender.Id, bob.Id, "dana@acme.test");
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*already uses*");
    }

    [Fact]
    public async Task RenameContactAsync_and_ChangeContactRoleAsync_persist()
    {
        var lender = await SeedLender();
        var dana = await _db.Contacts.FirstAsync(c => c.LenderClientId == lender.Id);

        await _svc.RenameContactAsync(lender.Id, dana.Id, "Dana Smith");
        await _svc.ChangeContactRoleAsync(lender.Id, dana.Id, ContactRole.Executive);

        var reloaded = await _db.Contacts.FindAsync(dana.Id);
        reloaded!.FullName.Should().Be("Dana Smith");
        reloaded.Role.Should().Be(ContactRole.Executive);
    }
}
