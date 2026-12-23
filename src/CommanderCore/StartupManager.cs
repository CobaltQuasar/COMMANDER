using System;
using System.IO;
using Microsoft.Win32;

namespace CommanderCore
{
    public static class StartupManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private static string _valueName = "Commander";
        private static string _exeName = "Commander.exe";

        public static void Configure(string valueName, string exeName)
        {
            _valueName = valueName;
            _exeName = exeName;
        }

        public static string ValueName => _valueName;

        public static string ExecutablePath
        {
            get
            {
                try
                {
                    string? processPath = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(processPath) &&
                        Path.GetFileName(processPath).Equals(_exeName, StringComparison.OrdinalIgnoreCase))
                    {
                        return processPath;
                    }

                    string candidate = Path.Combine(AppContext.BaseDirectory, _exeName);
                    return File.Exists(candidate) ? candidate : (processPath ?? candidate);
                }
                catch
                {
                    return Path.Combine(AppContext.BaseDirectory, _exeName);
                }
            }
        }

        public static bool IsEnabled()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                return key?.GetValue(_valueName) != null;
            }
            catch
            {
                return false;
            }
        }

        public static bool SetEnabled(bool enabled)
        {
            try
            {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
                if (enabled)
                {
                    string command = "\"" + ExecutablePath + "\" --startup";
                    key.SetValue(_valueName, command, RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(_valueName, false);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
