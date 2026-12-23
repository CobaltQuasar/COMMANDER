using System.Windows;

namespace CommanderCore
{
    public static class BiosDialogs
    {
        public static bool Confirm(Window owner, string title, string message, bool danger = false,
                                   string okText = "Yes", string cancelText = "No")
        {
            return BiosWindow.Confirm(owner, title, message, danger, okText, cancelText);
        }

        public static string? Prompt(Window owner, string title, string message, string initial,
                                     double width = 680)
        {
            return BiosWindow.Prompt(owner, title, message, initial, width);
        }

        public static void Info(Window owner, string title, string message)
        {
            BiosWindow.Info(owner, title, message);
        }

        public static void Error(Window owner, string title, string message)
        {
            BiosWindow.Error(owner, title, message);
        }

        public static void Help(Window owner, string title, string text)
        {
            BiosWindow.Help(owner, title, text);
        }
    }
}
