#:property TargetFramework=net11.0-windows
#:property PublishAot=false
// Installs the desktop application for the current user: publishes it, copies it to %LOCALAPPDATA%\Programs\StoryPoint
// and adds it to the Start menu with its icon. Run it again to update. Nothing needs an administrator.
// Usage, from the repository root:
//   dotnet run --file ops/Install.cs                 install or update
//   dotnet run --file ops/Install.cs -- --uninstall  remove it (documents and settings stay)
// What is replaced or removed is moved to D:\Dev\BuildArtifacts\trash, never deleted.
using System.Diagnostics;

const string Name = "StoryPoint";
const string Program = "StoryPoint.Desktop.exe";
const string Artifacts = @"D:\Dev\BuildArtifacts";

var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
var trash = Path.Combine(Artifacts, "trash", $"storypoint-install-{DateTime.Now:yyyyMMdd-HHmmss}");

if (args is not ([] or ["--uninstall"]))
{
    Console.Error.WriteLine("Usage: dotnet run --file ops/Install.cs [-- --uninstall]");
    return 2;
}
if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Program))
        .Any(p => p.MainModule?.FileName.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == true))
{
    Console.Error.WriteLine("The installed StoryPoint is running. Close it and try again.");
    return 1;
}

if (args is ["--uninstall"])
{
    var found = false;
    foreach (var item in new[] { shortcut, target }.Where(Path.Exists))
    {
        MoveToTrash(item);
        found = true;
    }
    Console.WriteLine(found ? $"Removed. The files are in {trash}" : "StoryPoint is not installed.");
    return 0;
}

if (!File.Exists(Path.Combine("src", "StoryPoint.Desktop", "StoryPoint.Desktop.csproj")))
{
    Console.Error.WriteLine("Run this from the repository root.");
    return 1;
}

// Published apart from the other builds, into an empty folder, so that nothing old is carried along.
var published = Path.Combine(Artifacts, "tmp", $"storypoint-publish-{DateTime.Now:yyyyMMdd-HHmmss}");
var publish = new ProcessStartInfo("dotnet") { UseShellExecute = false };
foreach (var argument in new[] { "publish", Path.Combine("src", "StoryPoint.Desktop"), "-c", "Release", "-o", published, "-v", "q", "--nologo" })
    publish.ArgumentList.Add(argument);
using (var run = Process.Start(publish)!)
{
    run.WaitForExit();
    if (run.ExitCode != 0) return run.ExitCode;
}
foreach (var needed in new[] { Program, "StoryPoint.ScriptWorker.runtimeconfig.json", Path.Combine("fonts", "DejaVuSans.ttf") })
    if (!File.Exists(Path.Combine(published, needed)))
    {
        Console.Error.WriteLine($"The published application lacks {needed}. Nothing was installed.");
        return 1;
    }

if (Directory.Exists(target)) MoveToTrash(target);
Directory.CreateDirectory(Path.GetDirectoryName(target)!);
Copy(published, target);

dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
dynamic link = shell.CreateShortcut(shortcut);
link.TargetPath = Path.Combine(target, Program);
link.WorkingDirectory = target;
link.IconLocation = Path.Combine(target, Program) + ",0";
link.Description = "Presentations and visual stories";
link.Save();

Directory.Move(published, Path.Combine(Directory.CreateDirectory(trash).FullName, "publish"));
Console.WriteLine($"""
    Installed in  {target}
    Start menu    {shortcut}
    """);
return 0;

void MoveToTrash(string path)
{
    var place = Path.Combine(Directory.CreateDirectory(trash).FullName, Path.GetFileName(path));
    // The installation and the trash can be on different drives, where a folder cannot be moved.
    if (File.Exists(path)) { File.Copy(path, place); File.Delete(path); }
    else { Copy(path, place); Directory.Delete(path, recursive: true); }
}

static void Copy(string from, string to)
{
    // Debug symbols are not needed to run the program, and those of the native libraries are large.
    foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)))
    {
        var copy = Path.Combine(to, Path.GetRelativePath(from, file));
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(file, copy);
    }
}
