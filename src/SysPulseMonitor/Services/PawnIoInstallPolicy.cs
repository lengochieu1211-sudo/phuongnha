using System.Security.Cryptography;

namespace SysPulseMonitor.Services;

internal enum PawnIoPresence { Unknown, Missing, Installed }
internal enum PawnIoInstallStatus { Ready, Declined, Existing, UnknownPresence, Busy, InvalidPackage, Cancelled, Installed, RestartRequired, Unverified, Failed }

internal readonly record struct PawnIoInstallResult(PawnIoInstallStatus Status, int? ExitCode = null);

/// <summary>Pure policy: consent and a known-absent shared installation are prerequisites.</summary>
internal static class PawnIoInstallPolicy
{
    internal const string Version = "2.2.0";
    internal const string Sha256 = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032";
    internal const int SizeBytes = 3410960;

    internal static PawnIoInstallStatus BeforeLaunch(bool consent, PawnIoPresence presence) =>
        !consent ? PawnIoInstallStatus.Declined : presence switch
        {
            PawnIoPresence.Installed => PawnIoInstallStatus.Existing,
            PawnIoPresence.Missing => PawnIoInstallStatus.Ready,
            _ => PawnIoInstallStatus.UnknownPresence
        };

    internal static bool Verify(Stream package)
    {
        return package.CanRead && package.CanSeek && package.Length == SizeBytes &&
            package.Position == 0 &&
            string.Equals(Convert.ToHexString(SHA256.HashData(package)), Sha256, StringComparison.OrdinalIgnoreCase);
    }

    internal static PawnIoInstallResult AfterExit(int exitCode, PawnIoPresence presence) =>
        new(exitCode switch
        {
            0 when presence == PawnIoPresence.Installed => PawnIoInstallStatus.Installed,
            0 => PawnIoInstallStatus.Unverified,
            3010 => PawnIoInstallStatus.RestartRequired,
            1223 => PawnIoInstallStatus.Cancelled,
            _ => PawnIoInstallStatus.Failed
        }, exitCode);
}
