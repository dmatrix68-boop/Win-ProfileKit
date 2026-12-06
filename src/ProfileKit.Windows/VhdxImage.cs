using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using ProfileKit.Core.Inventory;
using ProfileKit.Core.Paths;
using static ProfileKit.Core.Text.Localizer;

namespace ProfileKit.Windows;

/// <summary>
/// Windows-Installation, die von außen gelesen wird: eingebundene VHDX (<see cref="VhdxImage"/>) oder das
/// Systemlaufwerk eines anderen Rechners über eine Freigabe (<see cref="RemoteWindowsSource"/>). Hives werden in
/// einen temporären Ordner kopiert und von dort geladen, weil Windows beim Laden Protokolle schreibt.
/// </summary>
[SupportedOSPlatform("windows")]
public abstract class OfflineWindowsSource : IDisposable
{
    private readonly string _tempDir;
    private HiveMount? _software;
    private bool _disposed;

    protected OfflineWindowsSource(string root, string machineName)
    {
        Root = root;
        MachineName = machineName;
        _tempDir = Path.Combine(Path.GetTempPath(), "Win-ProfileKit", "offline-" + Guid.NewGuid().ToString("N")[..8]);
    }

    /// <summary>Wurzel der Windows-Installation, z. B. <c>F:\</c> oder <c>\\PC\C$</c>.</summary>
    public string Root { get; }

    /// <summary>Name des Quellrechners.</summary>
    public string MachineName { get; }

    public IReadOnlyList<OfflineUser> Users { get; private set; } = [];

    /// <summary>true, wenn der SOFTWARE-Hive gelesen werden konnte (HKLM-Werte und Programmliste verfügbar).</summary>
    public bool HasMachineHive => _software is not null;

    /// <summary>Text für Meldungen, z. B. „VHDX“ oder „Netzwerk“.</summary>
    protected abstract string Kind { get; }

    /// <summary>
    /// Liest den SOFTWARE-Hive (ProfileList → Benutzer). Ist er gesperrt (laufender Rechner) und <paramref name="optional"/>,
    /// werden die Benutzer aus dem Users-Ordner ermittelt und HKLM bleibt leer.
    /// </summary>
    protected void LoadUsers(bool optional)
    {
        Directory.CreateDirectory(_tempDir);
        Dictionary<string, string>? profileList = null;
        try
        {
            var copy = CopyHive(OfflineImageLayout.SoftwareHive(Root), Path.Combine(_tempDir, "SOFTWARE"));
            _software = HiveMount.Load(copy);
            profileList = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var root = _software.OpenRoot(writable: false);
            using var list = root.OpenSubKey(@"Microsoft\Windows NT\CurrentVersion\ProfileList");
            foreach (var sid in list?.GetSubKeyNames() ?? [])
            {
                if (!sid.StartsWith("S-1-5-21-", StringComparison.Ordinal)) continue;
                using var key = list!.OpenSubKey(sid);
                if (key?.GetValue("ProfileImagePath", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) is string path)
                    profileList[sid] = path;
            }
        }
        catch (Exception ex) when (optional && ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine(T("warning", T("remote-no-software", ex.Message)));
            _software?.Dispose();
            _software = null;
        }
        Users = OfflineImageLayout.FindUsers(Root, profileList);
    }

    /// <summary>Öffnet einen Benutzer nur lesend als Quelle für capture/collect.</summary>
    public UserTarget OpenUser(string userName)
    {
        var user = Users.FirstOrDefault(u => u.UserName.Equals(userName, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(T("vhdx-user-unknown", userName, string.Join(", ", Users.Select(u => u.UserName))));

        var userTemp = Path.Combine(_tempDir, user.UserName);
        Directory.CreateDirectory(userTemp);
        string ntuserCopy;
        try { ntuserCopy = CopyHive(PathText.Join(user.MountedProfilePath, "NTUSER.DAT"), Path.Combine(userTemp, "NTUSER.DAT")); }
        catch (IOException ex)
        {
            // Bei einem laufenden Rechner ist NTUSER.DAT gesperrt, solange der Benutzer angemeldet ist
            throw new InvalidOperationException(T("remote-user-locked", user.UserName, MachineName, ex.Message), ex);
        }
        var userHive = HiveMount.Load(ntuserCopy);
        HiveMount? classesHive = null;
        try
        {
            var usrClass = PathText.Join(user.MountedProfilePath, "AppData", "Local", "Microsoft", "Windows", "UsrClass.dat");
            if (File.Exists(usrClass))
            {
                try { classesHive = HiveMount.Load(CopyHive(usrClass, Path.Combine(userTemp, "UsrClass.dat")), userHive.MountName + "_Classes"); }
                catch (IOException) { /* gesperrt: Dateizuordnungen fehlen, der Rest geht */ }
            }

            var context = new UserContext
            {
                UserName = user.UserName,
                Sid = user.Sid,
                ProfilePath = user.MountedProfilePath,
                ProgramData = PathText.Join(Root, "ProgramData"),
                ProgramFiles = PathText.Join(Root, "Program Files"),
                ProgramFilesX86 = PathText.Join(Root, "Program Files (x86)"),
            };
            var registry = new WindowsRegistryBackend(userHive.OpenRoot(writable: false), classesHive?.OpenRoot(writable: false),
                ownsUserRoot: true, offlineSoftware: _software?.OpenRoot(writable: false), noMachine: _software is null);
            var target = new UserTarget(context, UserTargetMode.OfflineImage, registry)
            {
                OriginalProfilePath = user.OriginalProfilePath,
                SourceMachine = MachineName,
            };
            if (classesHive is not null) target.AddResource(classesHive);
            target.AddResource(userHive);
            return target;
        }
        catch
        {
            classesHive?.Dispose();
            userHive.Dispose();
            throw;
        }
    }

    /// <summary>Kopiert einen Hive samt Transaktionsprotokollen (.LOG1/.LOG2) und liefert den Pfad der Kopie.</summary>
    protected static string CopyHive(string source, string destination)
    {
        File.Copy(source, destination, overwrite: true);
        File.SetAttributes(destination, FileAttributes.Normal);
        foreach (var log in new[] { ".LOG", ".LOG1", ".LOG2" })
        {
            if (!File.Exists(source + log)) continue;
            try
            {
                File.Copy(source + log, destination + log, overwrite: true);
                File.SetAttributes(destination + log, FileAttributes.Normal);
            }
            catch (IOException) { /* Protokolle sind optional */ }
        }
        return destination;
    }

    /// <summary>Weitere Aufräumarbeiten der Unterklasse (z. B. Image trennen) – nach dem Entladen der Hives.</summary>
    protected virtual void Release() { }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _software?.Dispose();
        Release();
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Reste in %TEMP% sind unkritisch */ }
    }
}

/// <summary>
/// VHDX/VHD einer heruntergefahrenen VM als Quelle (SPEC 4.6, Punkt 3). Das Image wird schreibgeschützt eingebunden
/// und beim Freigeben wieder getrennt (sofern wir es eingebunden haben).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class VhdxImage : OfflineWindowsSource
{
    private readonly bool _attachedByUs;
    private readonly string? _assignedLetter;

    private VhdxImage(string imagePath, string root, bool attachedByUs, string? assignedLetter) : base(root, GuessMachineName(imagePath))
    {
        ImagePath = imagePath;
        _attachedByUs = attachedByUs;
        _assignedLetter = assignedLetter;
    }

    public string ImagePath { get; }

    protected override string Kind => "VHDX";

    public static VhdxImage Mount(string imagePath)
    {
        if (!UserProfiles.IsAdministrator()) throw new UnauthorizedAccessException(T("vhdx-needs-admin"));
        var full = Path.GetFullPath(imagePath);
        if (!File.Exists(full)) throw new FileNotFoundException(T("vhdx-not-found", full), full);

        // Eingebunden wird ohne Laufwerksbuchstaben: Windows vergibt sonst u. U. einen Buchstaben, der in einer anderen
        // Sitzung (Netzlaufwerk, subst) oder für einen gerade nicht angeschlossenen Datenträger schon belegt ist.
        var (volumes, alreadyAttached) = Attach(full);
        var windows = volumes.FirstOrDefault(v => OfflineImageLayout.IsWindowsRoot(v.Root));
        if (windows is null)
        {
            if (!alreadyAttached) Detach(full);
            throw new InvalidOperationException(T("vhdx-no-windows", full, volumes.Count == 0 ? "-" : string.Join(", ", volumes.Select(v => v.Root))));
        }

        var root = windows.Root;
        string? assigned = null;
        if (!alreadyAttached && windows.Letter is null && windows.VolumePath is not null)
        {
            assigned = DriveLetterScan.AssignFree(windows.VolumePath);
            if (assigned is null) Console.Error.WriteLine(T("warning", T("vhdx-no-free-letter", windows.VolumePath)));
            else root = assigned;
        }

        var image = new VhdxImage(full, root, !alreadyAttached, assigned);
        try
        {
            image.LoadUsers(optional: false);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    protected override void Release()
    {
        // Selbst vergebenen Buchstaben zuerst entfernen, sonst bleibt er in MountedDevices gemerkt
        if (_assignedLetter is not null) DriveLetterScan.Release(_assignedLetter);
        if (_attachedByUs) Detach(ImagePath);
    }

    private static readonly Regex CheckpointSuffix = new(@"_[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$", RegexOptions.CultureInvariant);

    private static string GuessMachineName(string imagePath) =>
        CheckpointSuffix.Replace(Path.GetFileNameWithoutExtension(imagePath), string.Empty);

    // ----------------------------------------------------------- Einbinden

    /// <summary>Volume des Images: Laufwerksbuchstabe (falls vorhanden) und Volume-Pfad <c>\\?\Volume{…}\</c>.</summary>
    private sealed record ImageVolume(string? Letter, string? VolumePath)
    {
        public string Root => Letter ?? VolumePath ?? string.Empty;
    }

    private static (List<ImageVolume> Volumes, bool AlreadyAttached) Attach(string path)
    {
        var storageType = path.EndsWith(".vhd", StringComparison.OrdinalIgnoreCase) ? "VHD" : "VHDX";
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $ProgressPreference = 'SilentlyContinue'
            $p = '{{path.Replace("'", "''")}}'
            $img = Get-DiskImage -ImagePath $p -StorageType {{storageType}} -ErrorAction SilentlyContinue
            $already = [bool]($img -and $img.Attached)
            if (-not $already) { $img = Mount-DiskImage -ImagePath $p -StorageType {{storageType}} -Access ReadOnly -NoDriveLetter -PassThru }
            "ALREADY=$already"
            $vols = @()
            for ($i = 0; $i -lt 20; $i++) {
                try {
                    $img = Get-DiskImage -ImagePath $p -StorageType {{storageType}}
                    $vols = @($img | Get-Disk | Get-Partition | Get-Volume -ErrorAction SilentlyContinue)
                } catch { $vols = @() }
                if ($vols.Count -gt 0) { break }
                Start-Sleep -Milliseconds 500
            }
            foreach ($v in $vols) {
                $letter = if ($v.DriveLetter) { "$($v.DriveLetter):\" } else { '' }
                if ($letter -or $v.Path) { "VOL=$letter|$($v.Path)" }
            }
            """;
        var (code, output, error) = RunPowerShell(script);
        if (code != 0)
        {
            var hint = error.Contains("used by another process", StringComparison.OrdinalIgnoreCase)
                       || error.Contains("von einem anderen Prozess verwendet", StringComparison.OrdinalIgnoreCase)
                ? " " + T("vhdx-in-use")
                : string.Empty;
            throw new InvalidOperationException(T("vhdx-mount-failed", path, error.Trim()) + hint);
        }
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var already = lines.Any(l => l.Equals("ALREADY=True", StringComparison.OrdinalIgnoreCase));
        var volumes = lines.Where(l => l.StartsWith("VOL=", StringComparison.Ordinal))
            .Select(l => l[4..].Split('|', 2))
            .Select(p => new ImageVolume(p[0].Length > 0 ? p[0] : null, p.Length > 1 && p[1].Length > 0 ? p[1] : null))
            .ToList();
        return (volumes, already);
    }

    private static void Detach(string path)
    {
        var storageType = path.EndsWith(".vhd", StringComparison.OrdinalIgnoreCase) ? "VHD" : "VHDX";
        var (code, _, error) = RunPowerShell($"$ProgressPreference = 'SilentlyContinue'; Dismount-DiskImage -ImagePath '{path.Replace("'", "''")}' -StorageType {storageType} | Out-Null");
        if (code != 0) Console.Error.WriteLine(T("warning", T("vhdx-detach-failed", path, error.Trim())));
    }

    private static (int Code, string Output, string Error) RunPowerShell(string script)
    {
        // -EncodedCommand statt "-Command -": Über stdin führt powershell.exe einen mehrzeiligen Block am Ende
        // des Skripts nicht aus, wenn keine Leerzeile folgt – die Volumes wurden so nie ausgegeben.
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded }) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("powershell.exe");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException("Mount-DiskImage");
        }
        return (process.ExitCode, stdout.Result, stderr.Result);
    }

}

/// <summary>
/// Systemlaufwerk eines anderen, laufenden Rechners über eine Freigabe, z. B. <c>\\ALT-PC\C$</c> (Administratorfreigabe).
/// Dateien werden direkt gelesen, die Registry des Benutzers aus einer Kopie seiner NTUSER.DAT – das geht nur, solange
/// er dort nicht angemeldet ist. Der SOFTWARE-Hive ist auf einem laufenden Rechner gesperrt; dann fehlen HKLM-Werte und
/// die Programmliste aus „Apps &amp; Features“.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RemoteWindowsSource : OfflineWindowsSource
{
    private RemoteWindowsSource(string root, string machine) : base(root, machine) { }

    protected override string Kind => "Netzwerk";

    /// <summary>
    /// Öffnet <paramref name="path"/>: <c>\\PC</c> (→ <c>\\PC\C$</c>), <c>\\PC\C$</c> oder <c>\\PC\C$\Users</c>; auch ein
    /// lokaler Pfad auf ein Windows-Laufwerk geht.
    /// </summary>
    public static RemoteWindowsSource Open(string path)
    {
        if (!UserProfiles.IsAdministrator()) throw new UnauthorizedAccessException(T("remote-needs-admin"));
        var root = OfflineImageLayout.NormalizeRemoteRoot(path);
        if (!Directory.Exists(PathText.Join(root, "Users")))
            throw new InvalidOperationException(T("remote-no-windows", root));
        var source = new RemoteWindowsSource(root, OfflineImageLayout.MachineFromRoot(root) ?? Environment.MachineName);
        try
        {
            source.LoadUsers(optional: true);
            return source;
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

}
