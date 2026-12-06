using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace NowCodingQuotaTray
{
    internal sealed class StartupRegistration
    {
        internal const string LaunchArgument = "--autostart";
        internal const string ValueName = "NowCodingTaskbar";
        internal static readonly StartupRegistration CurrentUser = new StartupRegistration(Registry.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Run");

        private readonly RegistryKey root;
        private readonly string path;

        internal StartupRegistration(RegistryKey root, string path) { this.root = root; this.path = path; }

        internal bool IsEnabled()
        {
            using (var key = root.OpenSubKey(path)) return ReadCommand(key) != null;
        }

        internal void SetEnabled(bool enabled, string executable)
        {
            if (enabled)
            {
                using (var key = root.CreateSubKey(path)) WriteCommand(key, executable);
            }
            else
            {
                using (var key = root.OpenSubKey(path, true))
                    if (key != null) key.DeleteValue(ValueName, false);
            }
        }

        internal void FollowUpdate(string executable)
        {
            using (var key = root.OpenSubKey(path, true))
                if (ReadCommand(key) != null) WriteCommand(key, executable);
        }

        internal static bool IsAccessError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is SecurityException;
        }

        private static string ReadCommand(RegistryKey key)
        {
            var command = key == null ? null : key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            return string.IsNullOrWhiteSpace(command) ? null : command;
        }

        private static void WriteCommand(RegistryKey key, string executable)
        {
            if (key == null) throw new IOException("The current user's startup key was unavailable.");
            // Run values accept up to 260 characters including arguments. Quote paths containing spaces.
            var command = "\"" + Path.GetFullPath(executable) + "\" " + LaunchArgument;
            if (command.Length > 260) throw new UserMessage("程序路径太长，无法设为开机自启。请将程序放到路径较短的位置后重试。");
            if (!string.Equals(ReadCommand(key), command, StringComparison.Ordinal))
                key.SetValue(ValueName, command, RegistryValueKind.String);
        }
    }
}
