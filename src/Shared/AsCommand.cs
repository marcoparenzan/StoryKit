using System.Diagnostics;
using System.Net.NetworkInformation;

namespace StoryKit.Hosting;

/// <summary>
/// A server started as a command (an installed .NET tool): it finds its files beside itself, listens on its own port
/// and opens the browser. Run from the repository, with <c>dotnet run</c>, nothing changes. Compiled into each server.
/// </summary>
internal static class AsCommand
{
    private const string NoBrowser = "--no-browser";

    // Published files are beside the program; a build of the repository has no wwwroot there.
    private static bool Installed => Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"));

    public static WebApplicationBuilder Builder(string[] args) => WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = [.. args.Where(a => a != NoBrowser)],
        ContentRootPath = Installed ? AppContext.BaseDirectory : null,
    });

    /// <summary>Runs the application; as a command, on <paramref name="port"/> unless addresses are given.</summary>
    public static void Run(WebApplication app, string[] args, int port)
    {
        if (!Installed)
        {
            app.Run();
            return;
        }
        var address = app.Configuration["urls"] is { Length: > 0 } asked ? asked.Split(';')[0] : $"http://localhost:{port}";
        var browser = !args.Contains(NoBrowser);
        if (app.Configuration["urls"] is not { Length: > 0 })
        {
            // Already running: show it rather than fail on the port.
            if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port))
            {
                Console.WriteLine($"Port {port} is in use: opening {address}.");
                if (browser) Open(address);
                return;
            }
            app.Urls.Add(address);
        }
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            Console.WriteLine($"Open {address}  (Ctrl+C stops it)");
            if (browser) Open(address);
        });
        app.Run();
    }

    private static void Open(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            Console.WriteLine($"The browser could not be opened: {e.Message}");
        }
    }
}
