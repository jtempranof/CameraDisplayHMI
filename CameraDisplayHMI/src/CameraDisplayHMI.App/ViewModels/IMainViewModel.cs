using System.ComponentModel;
using System.Windows.Media;

namespace CameraDisplayHMI.App.ViewModels
{
    public interface IMainViewModel : INotifyPropertyChanged
    {
        int SelectedCameraIndex { get; set; }
        string OpcDebug { get; set; }
        int TargetFps { get; set; }

        ImageSource? CurrentFrame { get; set; }

        // Método que el CameraService usará para empujar frames:
        void UpdateFrame(int cameraIndex, ImageSource frame);
    }
}