using System;
using System.Collections.Generic;
using PluginSdk.Logging;

namespace EasyWeld;

/// <summary>An error never turns the plugin off. It goes to the log, at most once a minute, as it can come back many times a second.</summary>
internal static class Errors
{
    internal static readonly TimeSpan LogPause = TimeSpan.FromMinutes(1);

    private static readonly Logger Log = Logger.Create(Plugin.Name);
    private static readonly Dictionary<string, DateTime> LoggedUntil = [];

    /// <summary>Tests replace it.</summary>
    internal static Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    public static void Report(string message, Exception exception)
    {
        string key = message + exception.GetType().FullName;
        if (LoggedUntil.TryGetValue(key, out DateTime until) && Now() < until)
            return;
        LoggedUntil[key] = Now() + LogPause;
        Log.Error(message, exception);
    }

    public static void Clear() => LoggedUntil.Clear();
}
