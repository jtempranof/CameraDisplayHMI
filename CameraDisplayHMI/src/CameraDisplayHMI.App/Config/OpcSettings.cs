namespace CameraDisplayHMI.App.Config
{
    public sealed class OpcSettings
    {
        public string OpcUaEndpoint { get; set; } = "";
        public string NodeId { get; set; } = "";
        public int[] CameraIndices { get; set; } = System.Array.Empty<int>();
        public int TargetFps { get; set; } = 15;
        public int PublishingIntervalMs { get; set; } = 1000;
        public int SamplingIntervalMs { get; set; } = 250;
    }
}