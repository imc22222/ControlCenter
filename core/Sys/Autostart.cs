using System.Diagnostics;

namespace ControlCenter.Core.Sys;

/// <summary>
/// Автозапуск через Планировщик заданий с наивысшими правами — так программа стартует при входе
/// в Windows без запроса UAC (ключ Run для программ с правами администратора не работает).
/// </summary>
public static class Autostart
{
    const string Task = "ControlCenter";

    public static bool Set(bool on, string? appExe)
    {
        try
        {
            ProcessStartInfo psi;
            if (on)
            {
                if (string.IsNullOrEmpty(appExe) || !File.Exists(appExe)) return false;
                psi = new ProcessStartInfo("schtasks.exe")
                {
                    ArgumentList = { "/Create", "/F", "/TN", Task, "/SC", "ONLOGON", "/RL", "HIGHEST", "/DELAY", "0000:15", "/TR", $"\"{appExe}\" --hidden" }
                };
            }
            else
            {
                psi = new ProcessStartInfo("schtasks.exe") { ArgumentList = { "/Delete", "/F", "/TN", Task } };
            }
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using var p = Process.Start(psi)!;
            p.WaitForExit(10000);
            return on ? p.ExitCode == 0 : true;
        }
        catch (Exception e)
        {
            Log.Write("autostart: " + e.Message);
            return false;
        }
    }
}
