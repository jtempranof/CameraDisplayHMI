using System;
using System.Threading.Tasks;

namespace CameraDisplayHMI.Core.Helpers;
public static class RetryHelper
{
    public static async Task RunAsync(Func<Task> action, int maxTries = 3, int delayMs = 1000)
    {
        for (int i = 0; i < maxTries; i++)
        {
            try { await action(); return; }
            catch
            {
                if (i == maxTries - 1) throw;
                await Task.Delay(delayMs);
            }
        }
    }
}
