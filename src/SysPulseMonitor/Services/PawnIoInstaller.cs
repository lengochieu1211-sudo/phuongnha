using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace SysPulseMonitor.Services;

/// <summary>Explicit, offline launch of the original signed vendor installer. Never installs a
/// driver on startup or changes the existing shared PawnIO driver/security settings.</summary>
internal static class PawnIoInstaller
{
    private const string ResourceName = "SysPulseMonitor.Resources.PawnIO_setup.exe";
    private static int _running;

    internal static PawnIoPresence DetectPresence()
    {
        try
        {
            // Check the existing LHM detection as well as the canonical service and both
            // uninstall registry views. A stopped service or incomplete existing install
            // still belongs to the system and must not be replaced automatically.
            if (LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled)
                return PawnIoPresence.Installed;
            using var machine64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var service = machine64.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            using var uninstall64 = machine64.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            using var machine32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var uninstall32 = machine32.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            return service != null || uninstall64 != null || uninstall32 != null
                ? PawnIoPresence.Installed : PawnIoPresence.Missing;
        }
        catch { return PawnIoPresence.Unknown; }
    }

    private static Stream? OpenPackage() => typeof(PawnIoInstaller).Assembly.GetManifestResourceStream(ResourceName);

    internal static bool VerifyEmbedded()
    {
        try
        {
            using var package = OpenPackage();
            return package != null && PawnIoInstallPolicy.Verify(package);
        }
        catch { return false; }
    }

    internal static Task<PawnIoInstallResult> InstallAsync(bool consent)
    {
        // A default-No dialog or any non-UI path must not extract or launch anything.
        if (!consent) return Task.FromResult(new PawnIoInstallResult(PawnIoInstallStatus.Declined));
        if (Interlocked.Exchange(ref _running, 1) != 0)
            return Task.FromResult(new PawnIoInstallResult(PawnIoInstallStatus.Busy));
        return Task.Run(async () =>
        {
            string? directory = null;
            string? path = null;
            try
            {
                var decision = PawnIoInstallPolicy.BeforeLaunch(true, DetectPresence());
                if (decision != PawnIoInstallStatus.Ready) return new PawnIoInstallResult(decision);
                using var package = OpenPackage();
                if (package == null || !PawnIoInstallPolicy.Verify(package))
                    return new PawnIoInstallResult(PawnIoInstallStatus.InvalidPackage);
                package.Position = 0;

                directory = Path.Combine(Path.GetTempPath(), "SysPulse-PawnIO-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                path = Path.Combine(directory, "PawnIO_setup.exe");
                using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    package.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }

                // Hash the extracted file again while holding an open read-only handle
                // that disallows writing or deleting it until the vendor process exits.
                using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (!PawnIoInstallPolicy.Verify(held))
                    return new PawnIoInstallResult(PawnIoInstallStatus.InvalidPackage);
                // Recheck in case another application installed its shared driver meanwhile.
                decision = PawnIoInstallPolicy.BeforeLaunch(true, DetectPresence());
                if (decision != PawnIoInstallStatus.Ready) return new PawnIoInstallResult(decision);

                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    Arguments = "-install -silent",
                    WorkingDirectory = Environment.SystemDirectory,
                    UseShellExecute = true,
                    Verb = "runas"
                });
                if (process == null) return new PawnIoInstallResult(PawnIoInstallStatus.Failed);
                await process.WaitForExitAsync().ConfigureAwait(false);
                return PawnIoInstallPolicy.AfterExit(process.ExitCode, DetectPresence());
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            {
                return new PawnIoInstallResult(PawnIoInstallStatus.Cancelled, 1223);
            }
            catch (Exception error)
            {
                Program.WriteStartupLog("PawnIO setup: " + error.GetType().Name);
                return new PawnIoInstallResult(PawnIoInstallStatus.Failed,
                    error is Win32Exception win32 ? win32.NativeErrorCode : null);
            }
            finally
            {
                // No recursive deletes: remove only our own known package and empty folder.
                try { if (path != null) File.Delete(path); } catch { }
                try { if (directory != null) Directory.Delete(directory, recursive: false); } catch { }
                Interlocked.Exchange(ref _running, 0);
            }
        });
    }
}
