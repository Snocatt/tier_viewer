using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace TierViewer;

/// <summary>
/// One window per exe: a second launch (double-clicking a file in Explorer) hands its paths to the
/// running copy through a named pipe and quits. Keyed by exe path, so a dev build and the installed
/// copy don't capture each other.
/// </summary>
public static class SingleInstance
{
    static Mutex? _mutex;
    static readonly string Id = AppInfo.Id + "-" + Convert.ToHexString(
        SHA1.HashData(Encoding.UTF8.GetBytes(AppInfo.ExePath.ToLowerInvariant())))[..12];

    /// <summary>True for the first copy. Otherwise the paths went to that copy and this one should exit.</summary>
    public static bool Claim(string[] args)
    {
        _mutex = new Mutex(true, @"Local\" + Id, out var first);
        if (first) return true;

        var paths = args.Select(a => { try { return a.Contains("://") || Modes.IsSwitch(a) ? a : Path.GetFullPath(a); } catch { return a; } });
        try
        {
            AllowSetForegroundWindow(-1); // let the running copy come to the front
            using var pipe = new NamedPipeClientStream(".", Id, PipeDirection.Out);
            pipe.Connect(3000);
            var bytes = Encoding.UTF8.GetBytes(string.Join("\n", paths));
            pipe.Write(bytes);
            return false;
        }
        catch { return true; } // the other copy isn't answering: run on our own
    }

    /// <summary>Calls <paramref name="received"/> (on a worker thread) with the paths of each later launch.</summary>
    public static void Listen(Action<string[]> received)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(Id, PipeDirection.In, 1);
                    pipe.WaitForConnection();
                    using var reader = new StreamReader(pipe, Encoding.UTF8);
                    var text = reader.ReadToEnd();
                    received(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                }
                catch { Thread.Sleep(200); }
            }
        }) { IsBackground = true, Name = "SingleInstance" };
        thread.Start();
    }

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);
}
