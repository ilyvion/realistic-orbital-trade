namespace RealisticOrbitalTrade.Tests;

internal static class LogCapture
{
    // Runs the action with these logging preferences and returns everything logged meanwhile. Sets
    // the fields directly because turning Prefs.DevMode off also turns Prefs.LogVerbose off and
    // resets other dev-only preferences.
    internal static List<string> Run(bool logVerbose, bool devMode, Action action)
    {
        List<string> messages = [];
        void record(string message, string stackTrace, LogType type)
        {
            messages.Add(message);
        }

        var originalLogVerbose = Prefs.data.logVerbose;
        var originalDevMode = Prefs.data.devMode;
        Application.logMessageReceived += record;
        try
        {
            Prefs.data.logVerbose = logVerbose;
            Prefs.data.devMode = devMode;
            action();
        }
        finally
        {
            Prefs.data.logVerbose = originalLogVerbose;
            Prefs.data.devMode = originalDevMode;
            Application.logMessageReceived -= record;
        }
        return messages;
    }
}
