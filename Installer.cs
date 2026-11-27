using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace BrightnessChanger;

/// <summary>
/// Per-user install/uninstall. The same exe is both the app and its installer:
/// run as "BrightnessSetup*.exe" it installs itself, run with --uninstall it removes itself.
/// </summary>
internal static class Installer
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Brightness";

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Brightness");

    public static string InstalledExe => Path.Combine(InstallDir, "Brightness.exe");

    private static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Brightness.lnk");

    private static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Brightness.lnk");

    public static bool IsSetupExe =>
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "")
            .StartsWith("BrightnessSetup", StringComparison.OrdinalIgnoreCase);

    public static bool IsInstalled => File.Exists(InstalledExe);
    public static bool HasDesktopShortcut => File.Exists(DesktopShortcut);

    public static string Version =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

    public static void Install(bool desktopShortcut)
    {
        StopInstalledInstances();

        Directory.CreateDirectory(InstallDir);
        File.Copy(Environment.ProcessPath!, InstalledExe, overwrite: true);

        CreateShortcut(StartMenuShortcut);
        if (desktopShortcut) CreateShortcut(DesktopShortcut);
        else if (File.Exists(DesktopShortcut)) File.Delete(DesktopShortcut);

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Brightness");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Baydn");
        key.SetValue("DisplayIcon", $"{InstalledExe},0");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("URLInfoAbout", "https://github.com/Baydn/BrightnessChanger");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
    }

    public static void Launch() =>
        Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });

    public static void RunUninstall(bool silent)
    {
        if (!silent && MessageBox.Show("Remove Brightness from this PC?", "Uninstall Brightness",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        StopInstalledInstances();
        TryDelete(StartMenuShortcut);
        TryDelete(DesktopShortcut);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);

        // This exe may be the one being removed, so delete the folder just after we exit.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{InstallDir}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });

        if (!silent) MessageBox.Show("Brightness has been removed.", "Uninstall Brightness", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Closes any running copy of the installed app (not this process) so its file can be replaced.</summary>
    private static void StopInstalledInstances()
    {
        int self = Environment.ProcessId;
        foreach (var name in new[] { "Brightness", "BrightnessChanger" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    try
                    {
                        if (p.Id == self) continue;
                        if (!string.Equals(p.MainModule?.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase)) continue;
                        p.CloseMainWindow();
                        if (!p.WaitForExit(3000)) { p.Kill(); p.WaitForExit(3000); }
                    }
                    catch { /* already gone or not ours */ }
                }
            }
        }
    }

    private static void CreateShortcut(string path)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            try
            {
                link.TargetPath = InstalledExe;
                link.WorkingDirectory = InstallDir;
                link.IconLocation = $"{InstalledExe},0";
                link.Description = "Adjust the brightness of every monitor";
                link.Save();
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
