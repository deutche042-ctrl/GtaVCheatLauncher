using System;
using System.IO;
using System.Text;

namespace GtaVCheatLauncher.Services
{
    /// <summary>
    /// Crash diagnostics. Never throws, never blocks: if logging fails the app keeps
    /// running exactly as it would have without it.
    /// </summary>
    internal static class CrashLog
    {
        private static readonly object Gate = new();

        public static string LogPath => Path.Combine(LogDirectory, "error.log");

        private static string LogDirectory
        {
            get
            {
                string root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GTA V Cheat Launcher");

                try
                {
                    Directory.CreateDirectory(root);
                    return root;
                }
                catch
                {
                    return Path.GetTempPath();
                }
            }
        }

        public static void Write(string message)
        {
            lock (Gate)
            {
                try
                {
                    var builder = new StringBuilder();
                    builder.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("] ");
                    builder.AppendLine(message);
                    File.AppendAllText(LogPath, builder.ToString());
                }
                catch
                {
                    // Diagnostics must never become the failure.
                }
            }
        }

        public static void Write(string context, Exception exception)
        {
            Write(context + Environment.NewLine + exception);
        }
    }
}
