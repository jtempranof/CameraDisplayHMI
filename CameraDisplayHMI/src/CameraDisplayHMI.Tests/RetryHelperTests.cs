using Xunit;
using CameraDisplayHMI.Core.Helpers;
using System.Threading.Tasks;

public class RetryHelperTests
{
    [Fact]
    public async Task RetryHelper_Retries_And_Succeeds()
    {
        int attempts = 0;
        await RetryHelper.RunAsync(async () =>
        {
            attempts++;
            if (attempts < 2) throw new System.Exception("fail once");
            await Task.CompletedTask;
        }, maxTries: 3, delayMs: 10);

        Assert.True(attempts >= 2);
    }
}
