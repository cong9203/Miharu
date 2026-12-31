using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Miharu.Core.Abstractions;

namespace Miharu.Infrastructure.Platform;

/// <summary>
/// Non-admin per-user Windows file association registration (<c>HKCU\Software\Classes</c>).
/// Registers ProgIds (<c>Miharu.CBZ</c>, <c>Miharu.CBR</c>, <c>Miharu.CB7</c>, <c>Miharu.PDF</c>),
/// <c>OpenWithProgids</c>, <c>Applications\Miharu.exe</c>, and directory <c>"Open with Miharu"</c>
/// while strictly respecting Windows 10/11 <c>UserChoice</c> protections.
/// </summary>
public sealed partial class WindowsFileAssociationService : IFileAssociationService
{
    private const int ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    private static readonly (string Extension, string ProgId, string FriendlyTypeName, bool ClaimDefaultWhenUnclaimed)[] Associations =
    [
        (".cbz", "Miharu.CBZ", "CBZ Comic Book Archive", true),
        (".cbr", "Miharu.CBR", "CBR Comic Book Archive", true),
        (".cb7", "Miharu.CB7", "CB7 Comic Book Archive", true),
        (".pdf", "Miharu.PDF", "PDF Document", false)
    ];

    public bool IsSupported => OperatingSystem.IsWindows();

    public FileAssociationStatus GetStatus()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new FileAssociationStatus(
                IsSupportedOnPlatform: false,
                IsRegistered: false,
                RegisteredExecutablePath: null,
                Summary: "File association registration is only available on Windows.");
        }

        return GetStatusWindows();
    }

    public FileAssociationResult RegisterCurrentUserAssociations(string executablePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            var unsupported = GetStatus();
            return new FileAssociationResult(false, unsupported.Summary, unsupported);
        }

        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            var current = GetStatusWindows();
            return new FileAssociationResult(false, "Could not locate Miharu.exe to register file associations.", current);
        }

        return RegisterCurrentUserAssociationsWindows(Path.GetFullPath(executablePath));
    }

    public FileAssociationResult UnregisterCurrentUserAssociations()
    {
        if (!OperatingSystem.IsWindows())
        {
            var unsupported = GetStatus();
            return new FileAssociationResult(false, unsupported.Summary, unsupported);
        }

        return UnregisterCurrentUserAssociationsWindows();
    }

    public FileAssociationResult OpenDefaultAppsSettings()
    {
        if (!OperatingSystem.IsWindows())
        {
            var unsupported = GetStatus();
            return new FileAssociationResult(false, unsupported.Summary, unsupported);
        }

        try
        {
            using Process? _ = Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:defaultapps",
                UseShellExecute = true
            });

            return new FileAssociationResult(true, "Opened Windows Default Apps settings.", GetStatusWindows());
        }
        catch (Exception ex)
        {
            return new FileAssociationResult(false, $"Could not open Windows Default Apps: {ex.Message}", GetStatusWindows());
        }
    }

    private const string DefaultClassesSubKey = @"Software\Classes";

    [SupportedOSPlatform("windows")]
    internal static FileAssociationStatus GetStatusWindows(string classesSubKeyPath = DefaultClassesSubKey, string? currentExecutablePathOverride = null)
    {
        try
        {
            string? currentExe = currentExecutablePathOverride ?? Environment.ProcessPath;
            using RegistryKey? cmdKey = Registry.CurrentUser.OpenSubKey($@"{classesSubKeyPath}\Miharu.CBZ\shell\open\command");
            string? rawCommand = cmdKey?.GetValue(null) as string;
            string? registeredExe = ExtractExecutablePathFromCommand(rawCommand);

            if (string.IsNullOrWhiteSpace(registeredExe))
            {
                return new FileAssociationStatus(
                    IsSupportedOnPlatform: true,
                    IsRegistered: false,
                    RegisteredExecutablePath: null,
                    Summary: "Not registered for Open With yet.");
            }

            bool matchesCurrentExe = !string.IsNullOrWhiteSpace(currentExe) &&
                                     string.Equals(Path.GetFullPath(registeredExe), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase);

            string summary = matchesCurrentExe
                ? "Registered for .cbz, .cbr, .cb7, .pdf, .zip, and image folders."
                : "Registered to a different Miharu path — toggle on to update.";

            return new FileAssociationStatus(
                IsSupportedOnPlatform: true,
                IsRegistered: matchesCurrentExe,
                RegisteredExecutablePath: registeredExe,
                Summary: summary);
        }
        catch (Exception ex)
        {
            return new FileAssociationStatus(
                IsSupportedOnPlatform: true,
                IsRegistered: false,
                RegisteredExecutablePath: null,
                Summary: $"Could not read registration status: {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    internal static FileAssociationResult RegisterCurrentUserAssociationsWindows(
        string fullExePath,
        string classesSubKeyPath = DefaultClassesSubKey,
        bool notifyShell = true)
    {
        if (string.IsNullOrWhiteSpace(fullExePath))
        {
            return new FileAssociationResult(
                false,
                "Could not locate Miharu.exe to register file associations.",
                GetStatusWindows(classesSubKeyPath));
        }

        try
        {
            string openCommand = $"\"{fullExePath}\" \"%1\"";
            string defaultIcon = $"\"{fullExePath}\",0";

            using RegistryKey classesRoot = Registry.CurrentUser.CreateSubKey(classesSubKeyPath, writable: true);

            // 1. Register ProgIds and extension mappings.
            foreach ((string extension, string progId, string friendlyTypeName, bool claimDefaultWhenUnclaimed) in Associations)
            {
                using (RegistryKey progIdKey = classesRoot.CreateSubKey(progId, writable: true))
                {
                    progIdKey.SetValue(null, friendlyTypeName, RegistryValueKind.String);
                    progIdKey.SetValue("FriendlyTypeName", friendlyTypeName, RegistryValueKind.String);

                    using (RegistryKey iconKey = progIdKey.CreateSubKey("DefaultIcon", writable: true))
                    {
                        iconKey.SetValue(null, defaultIcon, RegistryValueKind.String);
                    }

                    using (RegistryKey openCmdKey = progIdKey.CreateSubKey(@"shell\open\command", writable: true))
                    {
                        openCmdKey.SetValue(null, openCommand, RegistryValueKind.String);
                    }
                }

                using RegistryKey extKey = classesRoot.CreateSubKey(extension, writable: true);
                using (RegistryKey openWithKey = extKey.CreateSubKey("OpenWithProgids", writable: true))
                {
                    openWithKey.SetValue(progId, Array.Empty<byte>(), RegistryValueKind.None);
                }

                if (claimDefaultWhenUnclaimed && (notifyShell ? !HasUserChoiceProgId(extension) : true))
                {
                    string? existingDefault = extKey.GetValue(null) as string;
                    if (string.IsNullOrWhiteSpace(existingDefault) || IsMiharuProgId(existingDefault))
                    {
                        extKey.SetValue(null, progId, RegistryValueKind.String);
                    }
                }
            }

            // 2. Register Applications\Miharu.exe so Windows "Open with" & Default Apps pickers list Miharu cleanly (including .zip).
            string exeFileName = Path.GetFileName(fullExePath);
            using (RegistryKey appKey = classesRoot.CreateSubKey($@"Applications\{exeFileName}", writable: true))
            {
                appKey.SetValue("FriendlyAppName", "Miharu", RegistryValueKind.String);

                using (RegistryKey iconKey = appKey.CreateSubKey("DefaultIcon", writable: true))
                {
                    iconKey.SetValue(null, defaultIcon, RegistryValueKind.String);
                }

                using (RegistryKey openCmdKey = appKey.CreateSubKey(@"shell\open\command", writable: true))
                {
                    openCmdKey.SetValue(null, openCommand, RegistryValueKind.String);
                }

                using (RegistryKey supportedTypesKey = appKey.CreateSubKey("SupportedTypes", writable: true))
                {
                    supportedTypesKey.SetValue(".cbz", string.Empty, RegistryValueKind.String);
                    supportedTypesKey.SetValue(".zip", string.Empty, RegistryValueKind.String);
                    supportedTypesKey.SetValue(".cbr", string.Empty, RegistryValueKind.String);
                    supportedTypesKey.SetValue(".cb7", string.Empty, RegistryValueKind.String);
                    supportedTypesKey.SetValue(".pdf", string.Empty, RegistryValueKind.String);
                }
            }

            // 3. Optional Directory context menu: "Open with Miharu".
            using (RegistryKey dirVerbKey = classesRoot.CreateSubKey(@"Directory\shell\MiharuOpen", writable: true))
            {
                dirVerbKey.SetValue(null, "Open with Miharu", RegistryValueKind.String);
                dirVerbKey.SetValue("Icon", defaultIcon, RegistryValueKind.String);

                using RegistryKey dirCmdKey = dirVerbKey.CreateSubKey("command", writable: true);
                dirCmdKey.SetValue(null, openCommand, RegistryValueKind.String);
            }

            if (notifyShell)
            {
                SHChangeNotify(ShcneAssocChanged, ShcnfIdList, nint.Zero, nint.Zero);
            }

            FileAssociationStatus status = GetStatusWindows(classesSubKeyPath, fullExePath);
            return new FileAssociationResult(
                Succeeded: true,
                Message: "File associations registered.",
                Status: status);
        }
        catch (Exception ex)
        {
            return new FileAssociationResult(
                Succeeded: false,
                Message: $"Failed to register file associations: {ex.Message}",
                Status: GetStatusWindows(classesSubKeyPath, fullExePath));
        }
    }

    [SupportedOSPlatform("windows")]
    internal static FileAssociationResult UnregisterCurrentUserAssociationsWindows(
        string classesSubKeyPath = DefaultClassesSubKey,
        string? currentExecutablePathOverride = null,
        bool notifyShell = true)
    {
        try
        {
            using RegistryKey? classesRoot = Registry.CurrentUser.OpenSubKey(classesSubKeyPath, writable: true);
            if (classesRoot is not null)
            {
                // 1. Remove only Miharu's own ProgIds, OpenWithProgids entries, and Miharu-owned (Default) values.
                foreach ((string extension, string progId, _, _) in Associations)
                {
                    classesRoot.DeleteSubKeyTree(progId, throwOnMissingSubKey: false);

                    using RegistryKey? extKey = classesRoot.OpenSubKey(extension, writable: true);
                    if (extKey is null)
                    {
                        continue;
                    }

                    using (RegistryKey? openWithKey = extKey.OpenSubKey("OpenWithProgids", writable: true))
                    {
                        openWithKey?.DeleteValue(progId, throwOnMissingValue: false);
                    }

                    string? currentDefault = extKey.GetValue(null) as string;
                    if (IsMiharuProgId(currentDefault))
                    {
                        extKey.DeleteValue(string.Empty, throwOnMissingValue: false);
                    }
                }

                // 2. Remove Applications\Miharu.exe (and the current exe name if renamed in tests/builds).
                classesRoot.DeleteSubKeyTree(@"Applications\Miharu.exe", throwOnMissingSubKey: false);
                string? exePath = currentExecutablePathOverride ?? Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    string exeName = Path.GetFileName(exePath);
                    if (!string.IsNullOrWhiteSpace(exeName) &&
                        !string.Equals(exeName, "Miharu.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        classesRoot.DeleteSubKeyTree($@"Applications\{exeName}", throwOnMissingSubKey: false);
                    }
                }

                // 3. Remove Directory\shell\MiharuOpen context menu verb.
                classesRoot.DeleteSubKeyTree(@"Directory\shell\MiharuOpen", throwOnMissingSubKey: false);
            }

            if (notifyShell)
            {
                SHChangeNotify(ShcneAssocChanged, ShcnfIdList, nint.Zero, nint.Zero);
            }

            FileAssociationStatus status = GetStatusWindows(classesSubKeyPath, currentExecutablePathOverride);
            return new FileAssociationResult(
                Succeeded: true,
                Message: "File associations removed.",
                Status: status);
        }
        catch (Exception ex)
        {
            return new FileAssociationResult(
                Succeeded: false,
                Message: $"Failed to remove file associations: {ex.Message}",
                Status: GetStatusWindows(classesSubKeyPath, currentExecutablePathOverride));
        }
    }

    private static bool IsMiharuProgId(string? progId) =>
        !string.IsNullOrWhiteSpace(progId) &&
        progId.StartsWith("Miharu.", StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    private static bool HasUserChoiceProgId(string extension)
    {
        try
        {
            using RegistryKey? userChoiceKey = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{extension}\UserChoice");
            string? progId = userChoiceKey?.GetValue("ProgId") as string;
            return !string.IsNullOrWhiteSpace(progId);
        }
        catch
        {
            return false;
        }
    }

    private static string? ExtractExecutablePathFromCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        string trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            int closingQuote = trimmed.IndexOf('"', 1);
            return closingQuote > 1 ? trimmed[1..closingQuote] : null;
        }

        int firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? trimmed[..firstSpace] : trimmed;
    }

    [LibraryImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void SHChangeNotify(int wEventId, uint uFlags, nint dwItem1, nint dwItem2);
}
