namespace CameraDisplayHMI.Core.Interfaces;
public interface IOpcClient
{
    event System.Action<int>? CameraChanged;
    System.Threading.Tasks.Task StartAsync(string endpoint, string nodeId);
}
