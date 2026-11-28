using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CodeSharp;
using StoryPoint.Commands;
using StoryPoint.Format;
using StoryPoint.Model;

namespace StoryPoint.Scripting;

/// <summary>A script to run, with the document it works on.</summary>
public sealed record ScriptRequest(string Language, string Source, string FileName, Story Story)
{
    public string? CurrentSlideId { get; init; }
    public string[] SelectedIds { get; init; } = [];
}

/// <summary>What a script did. <see cref="Commands"/> have not been applied to anything yet.</summary>
public sealed record ScriptResult(bool Success, string Output, IReadOnlyList<string> Errors, ImmutableArray<ICommand> Commands)
{
    /// <summary>Animation sequences the script asked to play.</summary>
    public IReadOnlyList<string> Played { get; init; } = [];

    public static ScriptResult Failed(string error, string output = "") => new(false, output, [error], []);
}

public interface IScriptRunner
{
    /// <summary>Why scripts cannot be run; null when they can.</summary>
    string? Unavailable { get; }

    /// <summary>What the person must know before agreeing to run a script.</summary>
    string Warning { get; }

    Task<ScriptResult> RunAsync(ScriptRequest request, CancellationToken cancellationToken);
}

public sealed record ScriptLimits(TimeSpan Time, long MemoryBytes)
{
    public static ScriptLimits Default { get; } = new(TimeSpan.FromSeconds(30), 768L * 1024 * 1024);
}

// The messages between the application and the worker process, exchanged as files.
internal sealed record WorkerRequest(string Language, string Source, string FileName, string Story, string? CurrentSlideId, string[] SelectedIds);

internal sealed record WorkerResponse(bool Success, string Output, string[] Errors, string Commands, string[] Played);

/// <summary>The side that runs inside the worker process.</summary>
public static class ScriptHost
{
    public const int OutputLimit = 64 * 1024;

    /// <summary>Runs the request of a file and writes the response to another one.</summary>
    public static async Task RunFileAsync(string requestPath, string responsePath, LanguageRegistry languages, CancellationToken cancellationToken = default)
    {
        var output = new BoundedWriter(OutputLimit);
        WorkerResponse response;
        try
        {
            var request = JsonSerializer.Deserialize<WorkerRequest>(await File.ReadAllTextAsync(requestPath, cancellationToken))
                ?? throw new InvalidDataException("The request is empty.");
            var story = StoryYaml.Read(request.Story).Story;
            var api = new StoryApi(story, request.CurrentSlideId, request.SelectedIds);
            var errors = await Execute(languages, request, api, output, cancellationToken);
            response = new WorkerResponse(errors.Length == 0, output.ToString(), errors,
                // A script that failed changes nothing.
                CommandJson.Write(errors.Length == 0 ? api.Commands : []), errors.Length == 0 ? [.. api.Played] : []);
        }
        catch (Exception e)
        {
            response = new WorkerResponse(false, output.ToString(), [e.Message], "[]", []);
        }
        await File.WriteAllTextAsync(responsePath, JsonSerializer.Serialize(response), cancellationToken);
    }

    private static async Task<string[]> Execute(LanguageRegistry languages, WorkerRequest request, StoryApi api, TextWriter output, CancellationToken cancellationToken)
    {
        if (!languages.TryGet(Languages.Normalize(request.Language), out var language))
            return [$"Code in '{request.Language}' cannot be run. Available: {string.Join(", ", languages.All.Select(l => l.Id))}."];
        var console = (Console.Out, Console.Error);
        Console.SetOut(output);
        Console.SetError(output);
        try
        {
            await using var session = language.CreateSession(new SessionOptions { Output = output, Error = output, Input = TextReader.Null });
            session.SetVariable("story", api);
            var result = await session.RunAsync(new SourceText(request.Source, request.FileName), cancellationToken);
            return [.. result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())];
        }
        finally
        {
            Console.SetOut(console.Out);
            Console.SetError(console.Error);
        }
    }

    /// <summary>Keeps the first part of the output of a script.</summary>
    private sealed class BoundedWriter(int limit) : TextWriter
    {
        private readonly StringBuilder text = new();
        private bool cut;

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            lock (text)
            {
                if (text.Length < limit) text.Append(value);
                else cut = true;
            }
        }

        public override void Write(string? value)
        {
            foreach (var c in value ?? "") Write(c);
        }

        public override string ToString()
        {
            lock (text) return text.ToString().ReplaceLineEndings("\n") + (cut ? "\n[output cut]" : "");
        }
    }
}

public static class Languages
{
    /// <summary>The names people give to a language, mapped to the identifiers of CodeSharp.</summary>
    public static string Normalize(string language) => language.Trim().ToLowerInvariant() switch
    {
        "c#" or "cs" or "csx" => "csharp",
        "python" or "py" => "pysharp",
        var other => other,
    };

    public static bool CanRun(string language) => Normalize(language) is "csharp" or "pysharp";
}

/// <summary>
/// Runs each script in a new worker process limited in time and memory, which may not start other processes.
/// This protects the application from a script that loops, crashes or exhausts memory. It does <b>not</b> protect the
/// computer: the script runs with the rights of the user, who must agree to run it.
/// </summary>
public sealed class ProcessScriptRunner(string workerPath, ScriptLimits? limits = null) : IScriptRunner
{
    private const int MaxResponseBytes = 8 * 1024 * 1024;
    private readonly ScriptLimits limits = limits ?? ScriptLimits.Default;

    public string? Unavailable =>
        !OperatingSystem.IsWindows() ? "Running scripts is available only on Windows, where the worker process can be limited."
        : !File.Exists(workerPath) ? "The script worker is not installed."
        : null;

    public string Warning =>
        "This code runs with your own rights: it can read and change your files and use the network. "
        + $"It is stopped after {limits.Time.TotalSeconds:0} seconds. Run it only if you understand it and trust where it comes from.";

    public async Task<ScriptResult> RunAsync(ScriptRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable is { } reason || !OperatingSystem.IsWindows()) return ScriptResult.Failed(Unavailable ?? "Not available.");

        var folder = Directory.CreateTempSubdirectory("storypoint-script-");
        try
        {
            var requestPath = Path.Combine(folder.FullName, "request.json");
            var responsePath = Path.Combine(folder.FullName, "response.json");
            await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(new WorkerRequest(
                request.Language, request.Source, request.FileName, StoryYaml.Write(request.Story), request.CurrentSlideId, request.SelectedIds)), cancellationToken);

            using var process = new Process { StartInfo = StartInfo(requestPath, responsePath, folder.FullName) };
            using var job = new JobObject(limits.MemoryBytes);
            process.Start();
            var errors = new StringBuilder();
            process.ErrorDataReceived += (_, e) => { if (errors.Length < 4000 && e.Data is not null) errors.AppendLine(e.Data); };
            process.OutputDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();
            try
            {
                // The worker waits for this line, so that the limits are in force before any script code runs.
                job.Add(process);
                await process.StandardInput.WriteLineAsync("go");
                process.StandardInput.Close();

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(limits.Time);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return ScriptResult.Failed($"The script was stopped after {limits.Time.TotalSeconds:0.#} seconds.");
                }
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
            }
            return Read(responsePath) ?? ScriptResult.Failed(
                $"The script ended unexpectedly (exit code {process.ExitCode}); it may have used too much memory. {errors.ToString().Trim()}".Trim());
        }
        finally
        {
            try { folder.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* A temporary folder left behind is harmless. */ }
        }
    }

    private ProcessStartInfo StartInfo(string requestPath, string responsePath, string folder)
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path && File.Exists(path) ? path : "dotnet";
        var info = new ProcessStartInfo(host)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
        };
        foreach (var argument in new[] { workerPath, requestPath, responsePath }) info.ArgumentList.Add(argument);
        // The settings of the application, which may hold keys, are not passed on.
        var keep = new[] { "SystemRoot", "windir", "SystemDrive", "ComSpec", "PATH", "PATHEXT", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA", "APPDATA",
            "ProgramData", "ProgramFiles", "ProgramFiles(x86)", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "DOTNET_ROOT", "NUGET_PACKAGES" };
        var values = keep.Select(k => (k, Environment.GetEnvironmentVariable(k))).Where(v => v.Item2 is not null).ToList();
        info.Environment.Clear();
        foreach (var (name, value) in values) info.Environment[name] = value;
        return info;
    }

    /// <summary>The response comes from a process that ran untrusted code: it is checked like any other input.</summary>
    private static ScriptResult? Read(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            if (file.Length > MaxResponseBytes) return ScriptResult.Failed("The script produced too many changes.");
            var response = JsonSerializer.Deserialize<WorkerResponse>(File.ReadAllText(path));
            if (response is null) return null;
            var commands = CommandJson.Read(response.Commands);
            if (commands.Count > StoryApi.MaxCommands) return ScriptResult.Failed("The script produced too many changes.", response.Output);
            // A new file entry without its content would make the document impossible to save.
            if (commands.Any(c => c is AddResource)) return ScriptResult.Failed("A script cannot add files to the document.", response.Output);
            return new ScriptResult(response.Success, response.Output ?? "", response.Errors ?? [], [.. commands]) { Played = response.Played ?? [] };
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return ScriptResult.Failed("The answer of the script worker could not be read: " + e.Message);
        }
    }
}
