using Xunit;
using System.Text.Json;
using CameraDisplayHMI.App.Models;

public class ConfigTests
{
    [Fact]
    public void AppSettings_Deserialize_Ok()
    {
        var json = "{\"OpcUaEndpoint\":\"opc.tcp://1.2.3.4:4840\",\"NodeId\":\"ns=2;s=CameraToShow\",\"CameraIndices\":[0,1,2],\"TargetFps\":30}";
        var cfg = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.Equal("ns=2;s=CameraToShow", cfg!.NodeId);
        Assert.Equal(3, cfg.CameraIndices.Length);
        Assert.Equal(30, cfg.TargetFps);
    }
}
