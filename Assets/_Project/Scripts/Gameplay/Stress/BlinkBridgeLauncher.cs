using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Starts the webcam blink detector (DL/BlinkDetection/blink_bridge.py) when Play starts and stops it when Play ends,
/// so nobody has to launch it by hand. Toggle in Tools > Night Shift Janitor > Blink Bridge.
/// The venv python.exe on Windows is a launcher that spawns the real interpreter as a child process, so the whole
/// process tree is killed on stop (otherwise the orphaned interpreter would keep the webcam busy).
/// </summary>
public static class BlinkBridgeLauncher
{
    public const string AutoStartPref = "NSJ.BlinkBridge.AutoStart";
    public const string PreviewPref = "NSJ.BlinkBridge.Preview";
    const string DirectoryOverrideVariable = "NSJ_BLINK_BRIDGE_DIR";
    const string PidFileName = "blink_bridge.pid";
    const int ErrorTailLines = 15;

    static readonly object Sync = new object();
    static readonly Queue<string> ErrorTail = new Queue<string>();
    static Process _process;
    static volatile bool _stopping;

    public static bool IsRunning
    {
        get
        {
            try { return _process != null && !_process.HasExited; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public static bool AutoStartEnabled
    {
        get
        {
#if UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetBool(AutoStartPref, true);
#else
            return true;
#endif
        }
    }

    static bool PreviewEnabled
    {
        get
        {
#if UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetBool(PreviewPref, false);
#else
            return false;
#endif
        }
    }

    public static string BridgeDirectory
    {
        get
        {
            string overrideDir = Environment.GetEnvironmentVariable(DirectoryOverrideVariable);
            if (!string.IsNullOrWhiteSpace(overrideDir)) return overrideDir.Trim();
            string root = Directory.GetParent(Application.dataPath)?.FullName;   // project root in the Editor
            return root == null ? null : Path.Combine(root, "DL", "BlinkDetection");
        }
    }

    static string PidFile => Path.Combine(Application.temporaryCachePath, PidFileName);

    /// <summary>Call from the main thread after the UDP listener is bound.</summary>
    public static void Start() => Start(false);

    /// <param name="ignoreBlinkSetting">True for the hand-sigil panel, which needs the bridge's camera frames even when
    /// webcam blinks are turned off in Settings.</param>
    public static void Start(bool ignoreBlinkSetting)
    {
        if (!AutoStartEnabled || IsRunning ||
            (!ignoreBlinkSetting && !NightShiftJanitor.Gameplay.GameplayOptions.WebcamBlinkEnabled)) return;
        KillStaleProcess();

        string dir = BridgeDirectory;
        string python = dir == null ? null : Path.Combine(dir, ".venv", "Scripts", "python.exe");
        string script = dir == null ? null : Path.Combine(dir, "blink_bridge.py");
        if (python == null || !File.Exists(python) || !File.Exists(script))
        {
            Debug.Log($"[Blink] Webcam bridge not found in '{dir}'. Webcam blinks are off; hold B to close eyes.");
            return;
        }

        var info = new ProcessStartInfo(python, $"-u \"{script}\"" + (PreviewEnabled ? " --preview" : ""))
        {
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
        info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

        lock (Sync) ErrorTail.Clear();
        try
        {
            _stopping = false;
            var process = new Process { StartInfo = info, EnableRaisingEvents = true };
            process.OutputDataReceived += OnOutput;
            process.ErrorDataReceived += OnError;
            process.Exited += OnExited;
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _process = process;
            File.WriteAllText(PidFile, process.Id.ToString());
            Debug.Log("[Blink] Started webcam blink detector (DL/BlinkDetection/blink_bridge.py). It needs ~3 s to open the camera.");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Blink] Could not start the webcam blink detector: {e.Message}");
            _process = null;
        }
    }

    public static void Stop()
    {
        Process process = _process;
        _process = null;
        if (process == null) return;
        _stopping = true;
        try
        {
            if (!process.HasExited) KillTree(process.Id);
            if (!process.HasExited) process.Kill();
            process.WaitForExit(1500);
        }
        catch (Exception) { /* already gone */ }
        finally
        {
            process.Dispose();
            TryDeletePidFile();
        }
    }

    static void KillStaleProcess()
    {
        try
        {
            if (!File.Exists(PidFile)) return;
            if (int.TryParse(File.ReadAllText(PidFile).Trim(), out int pid))
            {
                try
                {
                    using (Process stale = Process.GetProcessById(pid))
                        if (!stale.HasExited && stale.ProcessName.StartsWith("python", StringComparison.OrdinalIgnoreCase))
                            KillTree(pid);
                }
                catch (ArgumentException) { /* no such process */ }
            }
            TryDeletePidFile();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Blink] Could not clean up a previous blink detector: {e.Message}");
        }
    }

    static void KillTree(int pid)
    {
        if (Application.platform != RuntimePlatform.WindowsEditor && Application.platform != RuntimePlatform.WindowsPlayer)
            return;
        var info = new ProcessStartInfo("taskkill", $"/PID {pid} /T /F")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using (Process taskkill = Process.Start(info))
            taskkill?.WaitForExit(3000);
    }

    static void TryDeletePidFile()
    {
        try { if (File.Exists(PidFile)) File.Delete(PidFile); }
        catch (Exception) { }
    }

    static void OnOutput(object sender, DataReceivedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Data)) return;
        string[] parts = e.Data.Split('\r');
        string line = parts[parts.Length - 1].Trim();
        if (line.StartsWith("Blink bridge ->", StringComparison.Ordinal))
            Debug.Log("[Blink] " + line);
    }

    static void OnError(object sender, DataReceivedEventArgs e)
    {
        string line = e.Data?.Trim();
        if (string.IsNullOrEmpty(line) || IsLibraryNoise(line)) return;
        lock (Sync)
        {
            ErrorTail.Enqueue(line);
            while (ErrorTail.Count > ErrorTailLines) ErrorTail.Dequeue();
        }
    }

    static bool IsLibraryNoise(string line) =>
        line.StartsWith("W0000", StringComparison.Ordinal) || line.StartsWith("I0000", StringComparison.Ordinal) ||
        line.StartsWith("INFO:", StringComparison.Ordinal) || line.StartsWith("WARNING: All log", StringComparison.Ordinal) ||
        line.StartsWith("WARNING: Logging before", StringComparison.Ordinal);

    static void OnExited(object sender, EventArgs e)
    {
        if (_stopping) return;
        int code = -1;
        try { code = ((Process)sender).ExitCode; } catch (Exception) { }
        string tail;
        lock (Sync) tail = string.Join("\n", ErrorTail);
        Debug.LogWarning($"[Blink] Webcam blink detector stopped unexpectedly (exit code {code}). " +
                         "Is the camera used by another program (live_test.py, Zalo, browser)? Hold B to close eyes.\n" + tail);
    }
}
