#:property PublishAot=false
// Installs the commands storypoint, storywords and storyimages as global .NET tools of the current user: each starts
// the server of its application and opens the browser. Run it again to update.
// Usage, from the repository root:
//   dotnet run --file ops/InstallCommands.cs                              all three
//   dotnet run --file ops/InstallCommands.cs -- storyimages               only those named
//   dotnet run --file ops/InstallCommands.cs -- --uninstall [names]       remove them (documents and settings stay)
// The packages go to D:\Dev\NuGetLocalFeed, each time with a new version.
using System.Diagnostics;
using System.Text.RegularExpressions;

const string Feed = @"D:\Dev\NuGetLocalFeed";
const string Prefix = "0.1.0-net11-preview.";
(string Command, string App)[] all = [("storypoint", "StoryPoint"), ("storywords", "StoryWords"), ("storyimages", "StoryImages")];

var uninstall = args.Contains("--uninstall");
var names = args.Where(a => a != "--uninstall").ToArray();
if (names.Except(all.Select(a => a.Command)).Any())
{
    Console.Error.WriteLine("Usage: dotnet run --file ops/InstallCommands.cs [-- [--uninstall] [storypoint] [storywords] [storyimages]]");
    return 2;
}
var chosen = all.Where(a => names.Length == 0 || names.Contains(a.Command)).ToList();
if (!uninstall && !File.Exists("StoryPoint.slnx"))
{
    Console.Error.WriteLine("Run this from the repository root.");
    return 1;
}

foreach (var (command, app) in chosen)
{
    var package = app + ".Tool";
    if (uninstall)
    {
        if (Run("tool", "uninstall", "-g", package) != 0) return 1;
        continue;
    }
    var pattern = new Regex($@"^{Regex.Escape(package)}\.{Regex.Escape(Prefix)}(\d+)\.nupkg$", RegexOptions.IgnoreCase);
    var latest = Directory.EnumerateFiles(Feed).Select(f => pattern.Match(Path.GetFileName(f)))
        .Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
    var version = Prefix + (latest + 1);
    if (Run("pack", Path.Combine("src", app + ".Server"), "-c", "Release", "-p:Version=" + version, "-v", "q", "--nologo") != 0) return 1;
    if (Run("tool", "update", "-g", package, "--version", version, "--add-source", Feed) != 0) return 1;
    Console.WriteLine($"{command}  {version}");
}
return 0;

static int Run(params string[] arguments)
{
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start)!;
    process.WaitForExit();
    return process.ExitCode;
}
