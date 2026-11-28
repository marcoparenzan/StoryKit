using System.Reflection;
using CodeSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using Diagnostic = CodeSharp.Diagnostic;

namespace StoryPoint.Scripting.CSharp;

/// <summary>
/// C# scripts (Roslyn scripting) behind the CodeSharp contract. It depends only on that contract, so that it can move
/// to the Science suite. Not claimed: cancellation of a running script and input redirection.
/// Output goes to the console of the process: a host that wants it redirects <see cref="Console"/>.
/// </summary>
/// <param name="references">Assemblies scripts can use, besides the basic ones.</param>
/// <param name="imports">Namespaces imported in every script.</param>
public sealed class CSharpLanguage(IEnumerable<Assembly>? references = null, IEnumerable<string>? imports = null) : ILanguage
{
    internal ScriptOptions Options { get; } = ScriptOptions.Default
        .AddReferences([typeof(object).Assembly, typeof(Console).Assembly, typeof(Enumerable).Assembly, typeof(List<>).Assembly, .. references ?? []])
        .AddImports(["System", "System.Linq", "System.Collections.Generic", .. imports ?? []]);

    public string Id => "csharp";
    public string DisplayName => "C#";
    public string Version => typeof(CSharpScript).Assembly.GetName().Version?.ToString(3) ?? "";
    public IReadOnlyList<string> FileExtensions { get; } = [".csx", ".cs"];
    public LanguageCapabilities Capabilities => LanguageCapabilities.Check | LanguageCapabilities.Evaluate | LanguageCapabilities.Variables;

    public ILanguageSession CreateSession(SessionOptions? options = null) => new CSharpSession(this, options ?? new());
}

/// <summary>The globals through which values reach a script. Public because scripts see it.</summary>
public sealed class ScriptValues
{
    public Dictionary<string, object?> __values { get; } = new(StringComparer.Ordinal);
}

internal sealed class CSharpSession : ILanguageSession
{
    private readonly CSharpLanguage language;
    private readonly ScriptValues values = new();
    private readonly HashSet<string> undeclared = new(StringComparer.Ordinal);
    private ScriptOptions options;
    private ScriptState<object>? state;

    public CSharpSession(CSharpLanguage language, SessionOptions settings)
    {
        this.language = language;
        options = language.Options;
        foreach (var (name, value) in settings.Variables ?? new Dictionary<string, object?>()) SetVariable(name, value);
    }

    public ILanguage Language => language;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public IReadOnlyDictionary<string, object?> Variables
    {
        get
        {
            var result = new Dictionary<string, object?>(values.__values, StringComparer.Ordinal);
            foreach (var variable in state?.Variables ?? []) result[variable.Name] = variable.Value;
            return result;
        }
    }

    public void SetVariable(string name, object? value)
    {
        if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name)) throw new ArgumentException($"'{name}' is not a C# name.", nameof(name));
        if (state?.GetVariable(name) is { IsReadOnly: false } existing)
        {
            existing.Value = value;
            return;
        }
        values.__values[name] = value;
        undeclared.Add(name);
        if (value is not null) options = options.AddReferences(value.GetType().Assembly);
    }

    public ValueTask<IReadOnlyList<Diagnostic>> CheckAsync(SourceText source, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Variables not yet declared are announced, so that using them is not reported.
        var declarations = string.Concat(undeclared.Select(Declaration));
        var script = declarations.Length == 0 && state is not null
            ? state.Script.ContinueWith(source.Text, options)
            : CSharpScript.Create(declarations + "\n#line 1\n" + source.Text, options, typeof(ScriptValues));
        return ValueTask.FromResult<IReadOnlyList<Diagnostic>>(
            [.. script.Compile(cancellationToken).Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Select(d => Map(d, source.FileName))]);
    }

    private string Declaration(string name)
    {
        var type = values.__values[name]?.GetType();
        var written = type is { IsPublic: true, IsGenericType: false } ? "global::" + type.FullName : "object";
        return $"var @{name} = ({written})__values[\"{name}\"]!;";
    }

    public async ValueTask<ExecutionResult> RunAsync(SourceText source, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            state ??= await CSharpScript.RunAsync("", options, values, typeof(ScriptValues), cancellationToken);
            foreach (var name in undeclared.ToArray())
            {
                state = await state.ContinueWithAsync(Declaration(name), options, cancellationToken: cancellationToken);
                undeclared.Remove(name);
            }
            state = await state.ContinueWithAsync(source.Text, options, cancellationToken: cancellationToken);
            return ExecutionResult.Ok(state.ReturnValue);
        }
        catch (CompilationErrorException e)
        {
            return ExecutionResult.Failed([.. e.Diagnostics.Select(d => Map(d, source.FileName))]);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return ExecutionResult.Failed(new Diagnostic("CS-RUNTIME", $"{e.GetType().Name}: {e.Message}"));
        }
    }

    public ValueTask<ExecutionResult> EvaluateAsync(SourceText expression, CancellationToken cancellationToken = default) =>
        RunAsync(new SourceText(expression.Text.Trim().TrimEnd(';'), expression.FileName), cancellationToken);

    private static Diagnostic Map(Microsoft.CodeAnalysis.Diagnostic d, string file)
    {
        var position = d.Location.GetLineSpan().StartLinePosition;
        return new Diagnostic(d.Id, d.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            Span: new SourceSpan(file, position.Line + 1, position.Character + 1));
    }
}
