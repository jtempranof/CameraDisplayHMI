using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Microsoft.Extensions.Options;
using CameraDisplayHMI.App.Config;

namespace CameraDisplayHMI.App.ViewModels
{
    public class MainViewModel : IMainViewModel
    {
        private int _selectedCameraIndex;
        private string _opcDebug = "";
        private int _targetFps;
        private ImageSource? _currentFrame;

        private readonly int[] _cameraIndices;

        public MainViewModel(IOptions<OpcSettings> options)
        {
            var s = options.Value;
            _targetFps = s.TargetFps;
            _cameraIndices = s.CameraIndices?.Length > 0 ? s.CameraIndices : new[] { 0 };

            // Arranca mostrando la primera cámara configurada
            _selectedCameraIndex = _cameraIndices[0];
        }

        public int SelectedCameraIndex
        {
            get => _selectedCameraIndex;
            set { if (_selectedCameraIndex != value) { _selectedCameraIndex = value; OnPropertyChanged(); } }
        }

        public string OpcDebug
        {
            get => _opcDebug;
            set { if (_opcDebug != value) { _opcDebug = value; OnPropertyChanged(); } }
        }

        public int TargetFps
        {
            get => _targetFps;
            set { if (_targetFps != value) { _targetFps = value; OnPropertyChanged(); } }
        }

        public ImageSource? CurrentFrame
        {
            get => _currentFrame;
            set { if (_currentFrame != value) { _currentFrame = value; OnPropertyChanged(); } }
        }

        public void UpdateFrame(int cameraIndex, ImageSource frame)
        {
            // Solo actualiza si el frame pertenece a la cámara seleccionada
            if (cameraIndex == SelectedCameraIndex)
                CurrentFrame = frame;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? n = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}
