using OpenCvSharp;

namespace CameraDisplayHMI.Core.Interfaces;
public interface ICameraService
{
    void OpenAll(int[] indices);
    Mat GetFrame(int camIndex);
}
