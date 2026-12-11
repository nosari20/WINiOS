using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace IosDevSetup.Services;

public static class Elevation
{
    /// <summary>Runs a PowerShell command in an elevated window (UAC prompt). The window stays
    /// open on error. Returns true on success, false on error or when the prompt was declined.</summary>
    public static async Task<bool> RunPowerShellAsync(string command, Action<string> log)
    {
        var script =
            "$ErrorActionPreference = 'Stop'\n" +
            "try {\n" + command + "\nWrite-Host 'Done.' -ForegroundColor Green; Start-Sleep -Seconds 2; exit 0\n}\n" +
            "catch { Write-Host $_ -ForegroundColor Red; Read-Host 'Press Enter to close'; exit 1 }";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo(SystemPrograms.PowerShell,
            $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        try
        {
            using var process = Process.Start(psi);
            if (process == null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            log("The administrator prompt was declined.");
            return false;
        }
        catch (Exception ex)
        {
            log("Could not run as administrator: " + ex.Message);
            return false;
        }
    }

    /// <summary>Quotes a value for PowerShell (single quotes).</summary>
    public static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";
}
