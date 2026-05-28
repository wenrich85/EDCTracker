using System.Reflection;
using System.Text.Json;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class JsonTemplateRegistry : ITemplateRegistry
{
    private readonly Dictionary<string, TemplateDescriptor> _byKey;

    public JsonTemplateRegistry()
    {
        var asm = typeof(JsonTemplateRegistry).Assembly;
        var manifestName = FindResource(asm, "EmailTemplates.templates.json")
            ?? throw new InvalidOperationException("Embedded resource EmailTemplates/templates.json not found.");

        using var manifestStream = asm.GetManifestResourceStream(manifestName)!;
        var manifestEntries = JsonSerializer.Deserialize<List<ManifestEntry>>(manifestStream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("templates.json failed to deserialize.");

        _byKey = new(StringComparer.Ordinal);
        foreach (var entry in manifestEntries)
        {
            var bodyResource = FindResource(asm, "EmailTemplates." + entry.File)
                ?? throw new InvalidOperationException($"Template body '{entry.File}' not found as embedded resource.");
            using var stream = asm.GetManifestResourceStream(bodyResource)!;
            using var reader = new StreamReader(stream);
            var body = reader.ReadToEnd();

            EnvironmentType? env = entry.Environment switch
            {
                "UAT" => EnvironmentType.UAT,
                "Production" => EnvironmentType.Production,
                null or "" => null,
                _ => throw new InvalidOperationException($"Unknown environment '{entry.Environment}' for template '{entry.Key}'.")
            };
            var strategy = Enum.Parse<RecipientStrategy>(entry.RecipientStrategy);

            _byKey[entry.Key] = new TemplateDescriptor(entry.Key, entry.Subject, body, env, strategy, entry.Label);
        }
    }

    public IReadOnlyList<TemplateDescriptor> All() => _byKey.Values.ToList();
    public TemplateDescriptor? Get(string key) => _byKey.TryGetValue(key, out var d) ? d : null;

    private static string? FindResource(Assembly asm, string suffix) =>
        asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.Ordinal));

    private record ManifestEntry(string Key, string File, string? Environment, string Subject,
        string RecipientStrategy, string Label);
}
