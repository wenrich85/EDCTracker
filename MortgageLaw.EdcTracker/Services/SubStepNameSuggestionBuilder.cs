using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public static class SubStepNameSuggestionBuilder
{
    public const int MaxSuggestions = 20;

    public static async Task<IReadOnlyList<string>> BuildAsync(
        AppDbContext db,
        Guid currentStepId,
        string templateStepKey,
        EnvironmentType env,
        IEnumerable<string> existingSubStepNames)
    {
        // Sub-step names used on the same template step in any other run with matching env.
        var historicalNames = await db.SubSteps
            .Where(s => s.WorkflowStepId != currentStepId
                        && db.Steps.Any(st => st.Id == s.WorkflowStepId
                                              && st.TemplateStepKey == templateStepKey
                                              && db.Runs.Any(r => r.Id == st.OnboardingRunId && r.EnvironmentType == env)))
            .Select(s => s.DisplayName)
            .ToListAsync();

        // Names from the canonical sub-step template items for this env + step key.
        var templateItemNames = await db.SubStepTemplateItems
            .Where(i => db.SubStepTemplates.Any(t => t.Id == i.SubStepTemplateId
                                                     && t.TemplateStepKey == templateStepKey
                                                     && t.EnvironmentType == env))
            .Select(i => i.DisplayName)
            .ToListAsync();

        var existing = existingSubStepNames.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Frequency-ranked, tiebreak alphabetical, capped.
        return historicalNames.Concat(templateItemNames)
            .Where(n => !string.IsNullOrWhiteSpace(n) && !existing.Contains(n))
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Key)
            .Take(MaxSuggestions)
            .ToList();
    }
}
