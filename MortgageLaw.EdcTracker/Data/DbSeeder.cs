using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        if (!await db.Templates.AnyAsync(t => t.EnvironmentType == EnvironmentType.UAT && t.Version == 1))
            db.Templates.Add(WorkflowTemplate.Create(EnvironmentType.UAT, 1, "UAT v1", WorkflowTemplates.Uat()));
        if (!await db.Templates.AnyAsync(t => t.EnvironmentType == EnvironmentType.Production && t.Version == 1))
            db.Templates.Add(WorkflowTemplate.Create(EnvironmentType.Production, 1, "Production v1", WorkflowTemplates.Production()));
        await db.SaveChangesAsync();
    }
}
