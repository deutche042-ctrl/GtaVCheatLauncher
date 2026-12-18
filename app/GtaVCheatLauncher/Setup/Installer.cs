using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace GtaVCheatLauncher.Setup
{
    internal enum RunMode
    {
        App,
        Install,
        Uninstall,
        UninstallRun
    }

    /// <summary>
    /// Installer logic. The published exe is both the app and the setup: run it from
    /// anywhere that is not the install folder and it offers to install itself, run the
    /// installed copy and it starts normally. Uninstalling relaunches a temporary copy so
    /// the install folder can be deleted. No extra payload copy, no second runtime.
    /// </summary>
    internal static class Installer
    {
        public const string AppDisplayName = "GTA V Cheat Launcher";
        public const string ExeFileName = "GtaVCheatLauncher.exe";
        public const string AppVersion = "1.4.0";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GTAVCheatLauncher";

        private static string SelfExePath => System.Reflection.Assembly.GetExecutingAssembly().Location;

        private static int CurrentProcessId
        {
            get
            {
                using (Process self = Process.GetCurrentProcess())
                {
                    return self.Id;
                }
            }
        }

        public static string DefaultInstallDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", AppDisplayName);

        public static string DesktopShortcut => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppDisplayName + ".lnk");

        public static string StartMenuShortcut => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppDisplayName + ".lnk");

        public static string ReadInstalledDir()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(UninstallKey);
                if (key?.GetValue("InstallLocation") is string dir && dir.Length > 0)
                {
                    return dir;
                }
            }
            catch
            {
                // Treat as not installed.
            }

            return DefaultInstallDir;
        }

        public static string InstalledExePath => Path.Combine(ReadInstalledDir(), ExeFileName);

        // ---- mode -------------------------------------------------------------

        public static RunMode ResolveMode(string[] args)
        {
            foreach (string raw in args)
            {
                string arg = raw.TrimStart('-', '/').ToLowerInvariant();

                if (arg.StartsWith("uninstall-run", StringComparison.Ordinal)) return RunMode.UninstallRun;
                if (arg.StartsWith("uninstall", StringComparison.Ordinal)) return RunMode.Uninstall;
                if (arg.StartsWith("install", StringComparison.Ordinal)) return RunMode.Install;
                if (arg == "app") return RunMode.App;
            }

            // Running the installed copy starts the app; running any other copy is a setup.
            string self = SelfExePath;
            if (!string.IsNullOrEmpty(self))
            {
                try
                {
                    if (string.Equals(Path.GetFullPath(self), Path.GetFullPath(InstalledExePath),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return RunMode.App;
                    }
                }
                catch
                {
                    // Fall through to setup.
                }
            }

            return RunMode.Install;
        }

        // ---- install ----------------------------------------------------------

        public static void Install(string targetDir, bool desktopShortcut, bool startMenuShortcut,
            IProgress<(int Percent, string Status)> progress)
        {
            string self = SelfExePath;
            if (string.IsNullOrEmpty(self))
            {
                throw new InvalidOperationException("Cannot locate the running executable.");
            }

            targetDir = Path.GetFullPath(targetDir);

            progress.Report((5, "Preparing…"));
            CloseRunningCopy(Path.Combine(targetDir, ExeFileName));
            Directory.CreateDirectory(targetDir);

            progress.Report((25, "Copying application files…"));
            string destination = Path.Combine(targetDir, ExeFileName);

            // Copy beside the target first so a failed copy never destroys a working install.
            string temporary = destination + ".new";
            File.Copy(self, temporary, overwrite: true);
            progress.Report((70, "Finalising…"));
            if (File.Exists(destination))
            {
                File.Delete(destination);
            }
            File.Move(temporary, destination);

            progress.Report((85, "Creating shortcuts…"));
            if (desktopShortcut)
            {
                Shortcuts.Create(DesktopShortcut, destination, targetDir, AppDisplayName);
            }
            else
            {
                TryDeleteFile(DesktopShortcut);
            }

            if (startMenuShortcut)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StartMenuShortcut)!);
                Shortcuts.Create(StartMenuShortcut, destination, targetDir, AppDisplayName);
            }
            else
            {
                TryDeleteFile(StartMenuShortcut);
            }

            progress.Report((95, "Registering in Apps & features…"));
            WriteUninstallEntry(targetDir, destination);

            progress.Report((100, "Installed"));
        }

        public static void Launch(string targetDir)
        {
            string exe = Path.Combine(targetDir, ExeFileName);
            if (!File.Exists(exe))
            {
                exe = InstalledExePath;
            }

            if (File.Exists(exe))
            {
                Process.Start(new ProcessStartInfo(exe)
                {
                    WorkingDirectory = Path.GetDirectoryName(exe)!,
                    UseShellExecute = true,
                });
            }
        }

        private static void WriteUninstallEntry(string targetDir, string exePath)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", AppDisplayName);
            key.SetValue("DisplayVersion", AppVersion);
            key.SetValue("Publisher", AppDisplayName);
            key.SetValue("DisplayIcon", exePath);
            key.SetValue("InstallLocation", targetDir);
            key.SetValue("UninstallString", "\"" + exePath + "\" /uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

            try
            {
                key.SetValue("EstimatedSize", (int)(new FileInfo(exePath).Length / 1024), RegistryValueKind.DWord);
            }
            catch
            {
                // Cosmetic only.
            }
        }

        // ---- uninstall --------------------------------------------------------

        /// <summary>Relaunches this exe from %TEMP% so the install folder can be removed.</summary>
        public static bool BeginUninstall(string installDir)
        {
            try
            {
                string self = SelfExePath;
                if (string.IsNullOrEmpty(self)) return false;

                string tempCopy = Path.Combine(Path.GetTempPath(),
                    "GTAV-Cheat-Launcher-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");

                File.Copy(self, tempCopy, overwrite: true);

                Process.Start(new ProcessStartInfo(tempCopy)
                {
                    Arguments = "/uninstall-run \"" + installDir + "\"",
                    UseShellExecute = true,
                });

                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void Uninstall(string installDir)
        {
            installDir = Path.GetFullPath(installDir);
            CloseRunningCopy(Path.Combine(installDir, ExeFileName));

            TryDeleteFile(DesktopShortcut);
            TryDeleteFile(StartMenuShortcut);

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
            }
            catch
            {
                // Ignore.
            }

            for (int attempt = 0; attempt < 6 && Directory.Exists(installDir); attempt++)
            {
                try
                {
                    Directory.Delete(installDir, recursive: true);
                }
                catch
                {
                    Thread.Sleep(400);
                }
            }
        }

        /// <summary>Deletes the temporary uninstall copy after this process exits.</summary>
        public static void ScheduleSelfDelete()
        {
            try
            {
                string self = SelfExePath;
                if (string.IsNullOrEmpty(self)) return;

                Process.Start(new ProcessStartInfo("cmd.exe")
                {
                    Arguments = "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + self + "\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
            }
            catch
            {
                // Worst case a small file stays in %TEMP%.
            }
        }

        // ---- helpers ----------------------------------------------------------

        private static void CloseRunningCopy(string exePath)
        {
            string processName = Path.GetFileNameWithoutExtension(exePath);

            foreach (Process process in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (process.Id == CurrentProcessId) continue;

                    bool samePath;
                    try
                    {
                        samePath = string.Equals(process.MainModule?.FileName, exePath, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        samePath = false;
                    }

                    if (!samePath) continue;

                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch
                {
                    // Ignore.
                }
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Ignore.
            }
        }
    }

    /// <summary>Minimal IShellLink wrapper for real .lnk shortcuts.</summary>
    internal static class Shortcuts
    {
        public static void Create(string linkPath, string targetPath, string workingDirectory, string description)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(targetPath);
                link.SetWorkingDirectory(workingDirectory);
                link.SetDescription(description);
                link.SetIconLocation(targetPath, 0);
                ((IPersistFile)link).Save(linkPath, true);
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink
        {
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010b-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);
            [PreserveSig]
            int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            [PreserveSig]
            int Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }
    }
}
