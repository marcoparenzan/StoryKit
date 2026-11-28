// Runs one script in a process of its own: ScriptWorker <request file> <response file>
// It starts only after the application writes a line on standard input, once the limits of the process are in force.
using CodeSharp;
using PySharp.CodeSharp;
using StoryPoint.Commands;
using StoryPoint.Model;
using StoryPoint.Scripting;
using StoryPoint.Scripting.CSharp;

if (args.Length != 2 || Console.ReadLine() != "go")
{
    Console.Error.WriteLine("This program is started by StoryPoint to run a script.");
    return 2;
}

var languages = new LanguageRegistry()
    .Register(new CSharpLanguage(
        [typeof(StoryApi).Assembly, typeof(Story).Assembly, typeof(ICommand).Assembly, typeof(StoryPoint.Geometry.Shapes).Assembly],
        ["StoryPoint.Model", "StoryPoint.Commands", "StoryPoint.Scripting"]))
    .Register(new PySharpLanguage());

await ScriptHost.RunFileAsync(args[0], args[1], languages);
return 0;
