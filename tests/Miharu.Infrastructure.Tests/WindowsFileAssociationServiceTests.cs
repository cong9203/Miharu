using System.Runtime.Versioning;
using Microsoft.Win32;
using Miharu.Core.Abstractions;
using Miharu.Infrastructure.Platform;

namespace Miharu.Infrastructure.Tests;

public sealed class WindowsFileAssociationServiceTests
{
    [Fact]
    public void RegisterAndUnregister_IsolatedHkcuRoot_CleansOnlyMiharuKeysAndPreservesUnrelatedApps()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        RunWindowsIsolatedRegistryTest();
    }

    [SupportedOSPlatform("windows")]
    private static void RunWindowsIsolatedRegistryTest()
    {
        string testRoot = $@"Software\Miharu.Tests\{Guid.NewGuid():N}";
        string classesPath = $@"{testRoot}\Classes";
        string fakeExePath = Path.Combine(Path.GetTempPath(), "Miharu.exe");

        try
        {
            // Seed unrelated app defaults and OpenWithProgids entries that must survive unregistration.
            using (RegistryKey seedClasses = Registry.CurrentUser.CreateSubKey(classesPath, writable: true))
            {
                using (RegistryKey cbzKey = seedClasses.CreateSubKey(".cbz", writable: true))
                {
                    using RegistryKey owKey = cbzKey.CreateSubKey("OpenWithProgids", writable: true);
                    owKey.SetValue("OtherReader.CBZ", Array.Empty<byte>(), RegistryValueKind.None);
                }

                using (RegistryKey pdfKey = seedClasses.CreateSubKey(".pdf", writable: true))
                {
                    pdfKey.SetValue(null, "OtherPdfViewer.Document", RegistryValueKind.String);
                    using RegistryKey owKey = pdfKey.CreateSubKey("OpenWithProgids", writable: true);
                    owKey.SetValue("OtherPdfViewer.Document", Array.Empty<byte>(), RegistryValueKind.None);
                }
            }

            // Initially unregistered.
            FileAssociationStatus initial = WindowsFileAssociationService.GetStatusWindows(classesPath, fakeExePath);
            Assert.True(initial.IsSupportedOnPlatform);
            Assert.False(initial.IsRegistered);

            // Register under isolated root (no SHChangeNotify side effects).
            FileAssociationResult registered = WindowsFileAssociationService.RegisterCurrentUserAssociationsWindows(
                fakeExePath,
                classesPath,
                notifyShell: false);
            Assert.True(registered.Succeeded);
            Assert.True(registered.Status.IsRegistered);

            // Unrelated .pdf default must not be overwritten.
            using (RegistryKey? pdfKey = Registry.CurrentUser.OpenSubKey($@"{classesPath}\.pdf"))
            {
                Assert.Equal("OtherPdfViewer.Document", pdfKey?.GetValue(null) as string);
            }

            // Unclaimed .cbz default should now point to Miharu.CBZ.
            using (RegistryKey? cbzKey = Registry.CurrentUser.OpenSubKey($@"{classesPath}\.cbz"))
            {
                Assert.Equal("Miharu.CBZ", cbzKey?.GetValue(null) as string);
            }

            // Unregister under isolated root.
            FileAssociationResult removed = WindowsFileAssociationService.UnregisterCurrentUserAssociationsWindows(
                classesPath,
                fakeExePath,
                notifyShell: false);
            Assert.True(removed.Succeeded);
            Assert.False(removed.Status.IsRegistered);

            using RegistryKey? afterClasses = Registry.CurrentUser.OpenSubKey(classesPath);
            Assert.NotNull(afterClasses);

            // All Miharu ProgIds, Applications\Miharu.exe, and Directory verb must be deleted.
            Assert.Null(afterClasses.OpenSubKey("Miharu.CBZ"));
            Assert.Null(afterClasses.OpenSubKey("Miharu.CBR"));
            Assert.Null(afterClasses.OpenSubKey("Miharu.CB7"));
            Assert.Null(afterClasses.OpenSubKey("Miharu.PDF"));
            Assert.Null(afterClasses.OpenSubKey(@"Applications\Miharu.exe"));
            Assert.Null(afterClasses.OpenSubKey(@"Directory\shell\MiharuOpen"));

            // Miharu-owned .cbz (Default) is cleared, while unrelated OpenWithProgids survives.
            using (RegistryKey? cbzKey = afterClasses.OpenSubKey(".cbz"))
            {
                Assert.NotNull(cbzKey);
                Assert.Null(cbzKey.GetValue(null));
                using RegistryKey? owKey = cbzKey.OpenSubKey("OpenWithProgids");
                Assert.Null(owKey?.GetValue("Miharu.CBZ"));
                Assert.NotNull(owKey?.GetValue("OtherReader.CBZ"));
            }

            // Unrelated .pdf (Default) and OpenWithProgids survive untouched.
            using (RegistryKey? pdfKey = afterClasses.OpenSubKey(".pdf"))
            {
                Assert.NotNull(pdfKey);
                Assert.Equal("OtherPdfViewer.Document", pdfKey.GetValue(null) as string);
                using RegistryKey? owKey = pdfKey.OpenSubKey("OpenWithProgids");
                Assert.Null(owKey?.GetValue("Miharu.PDF"));
                Assert.NotNull(owKey?.GetValue("OtherPdfViewer.Document"));
            }

            // Unregistering when already unregistered must succeed idempotently.
            FileAssociationResult idempotent = WindowsFileAssociationService.UnregisterCurrentUserAssociationsWindows(
                classesPath,
                fakeExePath,
                notifyShell: false);
            Assert.True(idempotent.Succeeded);
            Assert.False(idempotent.Status.IsRegistered);

            // Empty executable path must fail cleanly.
            FileAssociationResult invalidExe = WindowsFileAssociationService.RegisterCurrentUserAssociationsWindows(
                "   ",
                classesPath,
                notifyShell: false);
            Assert.False(invalidExe.Succeeded);

            // Registering with one path and checking against a different exe path reports unregistered with the old registered path.
            FileAssociationResult registeredA = WindowsFileAssociationService.RegisterCurrentUserAssociationsWindows(
                fakeExePath,
                classesPath,
                notifyShell: false);
            Assert.True(registeredA.Succeeded);

            string otherExePath = Path.Combine(Path.GetTempPath(), "MovedFolder", "Miharu.exe");
            FileAssociationStatus staleStatus = WindowsFileAssociationService.GetStatusWindows(classesPath, otherExePath);
            Assert.False(staleStatus.IsRegistered);
            Assert.Equal(fakeExePath, staleStatus.RegisteredExecutablePath);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testRoot, throwOnMissingSubKey: false);
        }
    }
}
