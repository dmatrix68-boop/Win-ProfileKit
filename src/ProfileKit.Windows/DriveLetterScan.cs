using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using ProfileKit.Core.Paths;

namespace ProfileKit.Windows;

/// <summary>
/// Ermittelt belegte Laufwerksbuchstaben und vergibt einen freien an ein Volume. Ein erhöht laufender Prozess sieht
/// die Netzlaufwerke und <c>subst</c>-Laufwerke der normalen Anmeldesitzung nicht (UAC trennt die Sitzungen); Windows
/// würde einen solchen Buchstaben beim Einbinden erneut vergeben. Deshalb werden alle Quellen zusammengetragen.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DriveLetterScan
{
    /// <summary>Belegte Buchstaben (<c>InUse</c>) und von Windows gemerkte (<c>Reserved</c>).</summary>
    public static (HashSet<char> InUse, HashSet<char> Reserved) Occupied()
    {
        var inUse = new HashSet<char>();
        var reserved = new HashSet<char>();

        // Volumes, globale und eigene Laufwerke dieser Sitzung
        foreach (var d in Environment.GetLogicalDrives()) Add(inUse, d);

        // Dauerhafte Netzlaufwerke aller angemeldeten Benutzer (auch der nicht erhöhten Sitzung)
        try
        {
            foreach (var sid in Registry.Users.GetSubKeyNames())
            {
                using var network = Registry.Users.OpenSubKey(sid + @"\Network");
                foreach (var letter in network?.GetSubKeyNames() ?? []) Add(inUse, letter);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }

        // Laufwerke aller Anmeldesitzungen (net use ohne /persistent, subst) – Objektverzeichnis \Sessions\0\DosDevices
        foreach (var letter in SessionDosDevices()) Add(inUse, letter);

        // Von der Bereitstellungsverwaltung gemerkte Buchstaben (z. B. abgezogene USB-/Thunderbolt-Datenträger)
        try
        {
            using var mounted = Registry.LocalMachine.OpenSubKey(@"SYSTEM\MountedDevices");
            foreach (var name in mounted?.GetValueNames() ?? [])
                if (name.StartsWith(@"\DosDevices\", StringComparison.OrdinalIgnoreCase)) Add(reserved, name);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }

        return (inUse, reserved);
    }

    /// <summary>
    /// Weist <paramref name="volumePath"/> (<c>\\?\Volume{…}\</c>) den ersten freien Buchstaben zu und liefert die Wurzel
    /// (<c>X:\</c>); null, wenn keiner frei ist oder die Zuweisung scheitert.
    /// </summary>
    public static string? AssignFree(string volumePath)
    {
        var volume = volumePath.EndsWith('\\') ? volumePath : volumePath + "\\";
        var (inUse, reserved) = Occupied();
        foreach (var letter in DriveLetters.Free(inUse, reserved))
        {
            var root = letter + @":\";
            // Zwischen Prüfung und Zuweisung kann ein anderer Datenträger den Buchstaben bekommen haben → nächsten probieren
            if (Directory.Exists(root)) continue;
            if (SetVolumeMountPoint(root, volume)) return root;
        }
        return null;
    }

    /// <summary>Gibt einen mit <see cref="AssignFree"/> vergebenen Buchstaben wieder frei (auch der Eintrag in MountedDevices verschwindet).</summary>
    public static void Release(string root)
    {
        var r = root.EndsWith('\\') ? root : root + "\\";
        DeleteVolumeMountPoint(r);
    }

    private static void Add(HashSet<char> set, string name)
    {
        if (DriveLetters.Parse(name) is { } c) set.Add(c);
    }

    // ----------------------------------------------------------- Objektverzeichnis

    private static IEnumerable<string> SessionDosDevices()
    {
        var result = new List<string>();
        try
        {
            foreach (var (luid, type) in ListDirectory(@"\Sessions\0\DosDevices"))
            {
                if (!type.Equals("Directory", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var (name, _) in ListDirectory(@"\Sessions\0\DosDevices\" + luid)) result.Add(name);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return result;
    }

    /// <summary>Einträge eines NT-Objektverzeichnisses (Name, Typ); leer, wenn es nicht geöffnet werden kann.</summary>
    private static List<(string Name, string Type)> ListDirectory(string path)
    {
        var entries = new List<(string, string)>();
        var name = new UNICODE_STRING { Length = (ushort)(path.Length * 2), MaximumLength = (ushort)(path.Length * 2 + 2), Buffer = Marshal.StringToHGlobalUni(path) };
        var namePtr = Marshal.AllocHGlobal(Marshal.SizeOf<UNICODE_STRING>());
        var buffer = Marshal.AllocHGlobal(BufferSize);
        try
        {
            Marshal.StructureToPtr(name, namePtr, false);
            var attributes = new OBJECT_ATTRIBUTES { Length = Marshal.SizeOf<OBJECT_ATTRIBUTES>(), ObjectName = namePtr, Attributes = OBJ_CASE_INSENSITIVE };
            if (NtOpenDirectoryObject(out var handle, DIRECTORY_QUERY, ref attributes) != 0) return entries;
            try
            {
                uint context = 0;
                for (var first = true; ; first = false)
                {
                    var status = NtQueryDirectoryObject(handle, buffer, BufferSize, true, first, ref context, out _);
                    if (status != 0) break; // STATUS_NO_MORE_ENTRIES oder Fehler
                    var info = Marshal.PtrToStructure<OBJECT_DIRECTORY_INFORMATION>(buffer);
                    entries.Add((Read(info.Name), Read(info.TypeName)));
                }
            }
            finally { NtClose(handle); }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            Marshal.FreeHGlobal(namePtr);
            Marshal.FreeHGlobal(name.Buffer);
        }
        return entries;
    }

    private static string Read(UNICODE_STRING s) =>
        s.Buffer == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(s.Buffer, s.Length / 2) ?? string.Empty;

    private const int BufferSize = 4096;
    private const uint DIRECTORY_QUERY = 0x0001;
    private const uint OBJ_CASE_INSENSITIVE = 0x40;

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OBJECT_ATTRIBUTES
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OBJECT_DIRECTORY_INFORMATION
    {
        public UNICODE_STRING Name;
        public UNICODE_STRING TypeName;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtOpenDirectoryObject(out IntPtr directoryHandle, uint desiredAccess, ref OBJECT_ATTRIBUTES objectAttributes);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryDirectoryObject(IntPtr directoryHandle, IntPtr buffer, int length,
        [MarshalAs(UnmanagedType.U1)] bool returnSingleEntry, [MarshalAs(UnmanagedType.U1)] bool restartScan, ref uint context, out uint returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtClose(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetVolumeMountPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetVolumeMountPoint(string volumeMountPoint, string volumeName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "DeleteVolumeMountPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteVolumeMountPoint(string volumeMountPoint);
}
