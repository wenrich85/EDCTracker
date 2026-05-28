using System.Collections.Concurrent;
using HandlebarsDotNet;
using HandlebarsDotNet.Compiler;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class HandlebarsTemplateRenderer : ITemplateRenderer
{
    private readonly IHandlebars _hb;
    private readonly ConcurrentDictionary<string, HandlebarsTemplate<object, object>> _cache = new();
    private int _compileCount;

    public int CompileCount => _compileCount;

    public HandlebarsTemplateRenderer()
    {
        _hb = Handlebars.Create();
        _hb.Configuration.ThrowOnUnresolvedBindingExpression = true;
        _hb.Configuration.UnresolvedBindingFormatter = "{{!path}}";
    }

    public string Render(string template, object context)
    {
        var compiled = _cache.GetOrAdd(template, t =>
        {
            Interlocked.Increment(ref _compileCount);
            return _hb.Compile(t);
        });
        try
        {
            return compiled(context);
        }
        catch (HandlebarsUndefinedBindingException ex)
        {
            throw new WorkflowException($"Cannot render: required placeholder '{ex.Path}' is missing or null.");
        }
    }
}
