using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace TierViewer;

/// <summary>What the graphics card is doing right now, read from nvidia-smi (NVIDIA cards only; null otherwise).</summary>
public sealed record GpuStatus(int Load, int MemoryUsed, int MemoryTotal, int Temperature)
{
    public int MemoryFree => MemoryTotal - MemoryUsed;
    public int MemoryPercent => MemoryTotal > 0 ? MemoryUsed * 100 / MemoryTotal : 0;

    /// <summary>"GPU 93% · VRAM 7.0/16 GB · 64°C"</summary>
    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, L.T("gpustatus.GPU {}% · VRAM {}/{} GB · {}°C", "GPU {0}% · VRAM {1:0.0}/{2:0} GB · {3}°C"), Load, MemoryUsed / 1024.0, MemoryTotal / 1024.0, Temperature);

    static string? _exe;
    static bool _missing;

    public static GpuStatus? Read()
    {
        if (_missing) return null;
        try
        {
            _exe ??= new[] { Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"), "nvidia-smi.exe" }.First(p => p == "nvidia-smi.exe" || File.Exists(p));
            var psi = new ProcessStartInfo(_exe, "--query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            };
            using var p = Process.Start(psi)!;
            var line = p.StandardOutput.ReadLine() ?? "";
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch (Exception) { } return null; }
            var parts = line.Split(',').Select(s => s.Trim()).ToArray();
            if (parts.Length < 4) return null;
            return new GpuStatus(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]));
        }
        catch (System.ComponentModel.Win32Exception) { _missing = true; return null; }
        catch (Exception) { return null; }
    }

    /// <summary>Freeze or thaw a helper program (used to let the graphics card cool down, or to pause a job).</summary>
    public static void Suspend(Process p, bool suspend)
    {
        try { if (suspend) NtSuspendProcess(p.Handle); else NtResumeProcess(p.Handle); }
        catch (Exception) { }
    }

    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr process);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr process);
}
