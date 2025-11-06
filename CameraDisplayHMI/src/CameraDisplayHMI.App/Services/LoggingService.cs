using System;
using System.IO;

namespace CameraDisplayHMI.App.Services;

public static class LoggingService
{
    private static readonly object _lock = new();
    private static readonly string _logPath = Path.Combine(AppContext.BaseDirectory, "hmi.log");

    public static void Log(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {message}";
        lock (_lock)
        {
            File.AppendAllLines(_logPath, new[] { line });
        }
    }
}
