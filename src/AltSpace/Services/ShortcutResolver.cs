using System.IO;
using System.Reflection;

namespace AltSpace.Services;

public sealed record ShortcutInfo(string TargetPath, string Arguments, string WorkingDirectory);

public static class ShortcutResolver
{
    public static bool IsShortcut(string path) =>
        string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase);

    public static ShortcutInfo? Resolve(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                return null;
            }

            var shell = Activator.CreateInstance(shellType)!;
            var shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { lnkPath });

            if (shortcut == null)
            {
                return null;
            }

            var target = GetString(shortcut, "TargetPath");
            if (string.IsNullOrEmpty(target))
            {
                return null;
            }

            return new ShortcutInfo(
                target,
                GetString(shortcut, "Arguments"),
                GetString(shortcut, "WorkingDirectory"));
        }
        catch
        {
            return null;
        }
    }

    private static string GetString(object obj, string property)
    {
        try
        {
            var value = obj.GetType().InvokeMember(
                property,
                BindingFlags.GetProperty,
                null,
                obj,
                null);
            return value?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }
}
