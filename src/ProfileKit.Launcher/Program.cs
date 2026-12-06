using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ProfileKit.Launcher;

/// <summary>
/// Startet die Oberfläche aus <c>app\</c>, damit im Root des Pakets nur die EXE-Dateien liegen.
/// Ist die Oberfläche framework-abhängig (Light-Paket), werden vorher die .NET-Runtime und die Windows App Runtime
/// (WinUI 3) geprüft und bei Bedarf über <c>app\Install-DotNetRuntime.ps1</c> bzw.
/// <c>app\Install-WindowsAppRuntime.ps1</c> installiert.
/// </summary>
internal static class Program
{
    private static readonly bool German = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    [STAThread]
    private static int Main()
    {
        var appDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app");
        var gui = Path.Combine(appDir, "profilekit-gui.exe");
        if (!File.Exists(gui))
            return Fail($"{gui} fehlt – bitte das ZIP vollständig entpacken.", $"{gui} is missing – please extract the whole ZIP.");

        var channel = RequiredRuntimeChannel(Path.Combine(appDir, "profilekit-gui.runtimeconfig.json"));
        if (channel is not null && !RuntimeInstalled(channel))
        {
            var script = Path.Combine(appDir, "Install-DotNetRuntime.ps1");
            if (!File.Exists(script))
                return Fail($".NET-Runtime {channel} fehlt und {script} wurde nicht gefunden.",
                            $".NET runtime {channel} is missing and {script} was not found.");
            using var install = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Channel {channel}") { UseShellExecute = false })!;
            install.WaitForExit();
            if (install.ExitCode != 0 || !RuntimeInstalled(channel))
                return Fail($".NET-Runtime {channel} konnte nicht installiert werden (Exitcode {install.ExitCode}).\n" +
                            $"Manuell: https://dotnet.microsoft.com/download/dotnet/{channel}",
                            $".NET runtime {channel} could not be installed (exit code {install.ExitCode}).\n" +
                            $"Manually: https://dotnet.microsoft.com/download/dotnet/{channel}");
        }

        // Light-Paket: WinUI 3 kommt aus der installierten Windows App Runtime
        if (RequiredWindowsAppRuntime(Path.Combine(appDir, "windowsappruntime.json")) is { } war &&
            !WindowsAppRuntimeInstalled(war.Channel, war.MinVersion))
        {
            var script = Path.Combine(appDir, "Install-WindowsAppRuntime.ps1");
            if (!File.Exists(script))
                return Fail($"Windows App Runtime {war.Channel} fehlt und {script} wurde nicht gefunden.",
                            $"Windows App Runtime {war.Channel} is missing and {script} was not found.");
            using var install = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -Channel {war.Channel} -MinVersion {war.MinVersion}") { UseShellExecute = false })!;
            install.WaitForExit();
            if (install.ExitCode != 0 || !WindowsAppRuntimeInstalled(war.Channel, war.MinVersion))
                return Fail($"Windows App Runtime {war.Channel} konnte nicht installiert werden (Exitcode {install.ExitCode}).\n" +
                            "Manuell: https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads",
                            $"Windows App Runtime {war.Channel} could not be installed (exit code {install.ExitCode}).\n" +
                            "Manually: https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads");
        }

        Process.Start(new ProcessStartInfo(gui) { UseShellExecute = false, WorkingDirectory = appDir })?.Dispose();
        return 0;
    }

    private sealed class WindowsAppRuntimeInfo
    {
        public string Channel = "";
        public Version MinVersion = new(0, 0, 0, 0);
    }

    /// <summary>Kanal und Mindestversion aus <c>windowsappruntime.json</c>; <c>null</c>, wenn WinUI 3 mitgeliefert ist.</summary>
    private static WindowsAppRuntimeInfo? RequiredWindowsAppRuntime(string infoFile)
    {
        if (!File.Exists(infoFile)) return null;
        var json = File.ReadAllText(infoFile);
        var channel = Regex.Match(json, "\"channel\"\\s*:\\s*\"(\\d+\\.\\d+)\"");
        var min = Regex.Match(json, "\"minVersion\"\\s*:\\s*\"(\\d+\\.\\d+\\.\\d+\\.\\d+)\"");
        if (!channel.Success) return null;
        return new WindowsAppRuntimeInfo
        {
            Channel = channel.Groups[1].Value,
            MinVersion = min.Success ? Version.Parse(min.Groups[1].Value) : new Version(0, 0, 0, 0),
        };
    }

    /// <summary>
    /// Ist das Framework-Paket <c>Microsoft.WindowsAppRuntime.&lt;Kanal&gt;</c> (x64, ab Mindestversion) für diesen Benutzer
    /// registriert? Vollständige Namen haben die Form <c>Microsoft.WindowsAppRuntime.1.8_8000.994.2142.0_x64__8wekyb3d8bbwe</c>.
    /// </summary>
    private static bool WindowsAppRuntimeInstalled(string channel, Version minVersion) =>
        PackagesByFamily($"Microsoft.WindowsAppRuntime.{channel}_8wekyb3d8bbwe").Any(fullName =>
        {
            var parts = fullName.Split('_');
            return parts.Length >= 3 && parts[2].Equals("x64", StringComparison.OrdinalIgnoreCase) &&
                   Version.TryParse(parts[1], out var version) && version >= minVersion;
        });

    private static List<string> PackagesByFamily(string family)
    {
        var result = new List<string>();
        uint count = 0, length = 0;
        // erst Größen abfragen (ERROR_INSUFFICIENT_BUFFER), dann lesen; 0 Pakete → ERROR_SUCCESS mit count 0
        var rc = GetPackagesByPackageFamily(family, ref count, null, ref length, IntPtr.Zero);
        if (rc != 122 || count == 0) return result;
        var names = new IntPtr[count];
        var buffer = Marshal.AllocHGlobal((int)length * 2);
        try
        {
            if (GetPackagesByPackageFamily(family, ref count, names, ref length, buffer) != 0) return result;
            for (var i = 0; i < count; i++)
                if (Marshal.PtrToStringUni(names[i]) is { } name) result.Add(name);
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return result;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string packageFamilyName, ref uint count, IntPtr[]? packageFullNames,
        ref uint bufferLength, IntPtr buffer);

    /// <summary>„11.0“ bei framework-abhängiger Oberfläche, <c>null</c> wenn sie self-contained ist.</summary>
    private static string? RequiredRuntimeChannel(string runtimeConfig)
    {
        if (!File.Exists(runtimeConfig)) return null;
        var json = File.ReadAllText(runtimeConfig);
        if (json.Contains("\"includedFrameworks\"")) return null;
        var m = Regex.Match(json, "\"name\"\\s*:\\s*\"Microsoft\\.NETCore\\.App\"\\s*,\\s*\"version\"\\s*:\\s*\"(\\d+\\.\\d+)\\.");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Dieselbe Suche wie Install-DotNetRuntime.ps1: Release-Version mit passender Hauptversion.</summary>
    private static bool RuntimeInstalled(string channel)
    {
        var major = channel.Split('.')[0];
        var pattern = new Regex("^" + major + @"\.\d+\.\d+$");
        return DotNetRoots().Any(root =>
        {
            var shared = Path.Combine(root, "shared", "Microsoft.NETCore.App");
            return Directory.Exists(shared) &&
                   Directory.GetDirectories(shared).Any(d => pattern.IsMatch(Path.GetFileName(d)));
        });
    }

    private static IEnumerable<string> DotNetRoots()
    {
        foreach (var name in new[] { "DOTNET_ROOT_X64", "DOTNET_ROOT" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } v) yield return v;
        string? registered = null;
        try
        {
            using var hklm32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = hklm32.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
            registered = key?.GetValue("InstallLocation") as string;
        }
        catch (Exception) { }
        if (!string.IsNullOrEmpty(registered)) yield return registered!;
        var programFiles = Environment.GetEnvironmentVariable("ProgramW6432") ??
                           Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Path.Combine(programFiles, "dotnet");
    }

    private static int Fail(string german, string english)
    {
        MessageBoxW(IntPtr.Zero, German ? german : english, "Win-ProfileKit", 0x10 /* MB_ICONERROR */);
        return 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
