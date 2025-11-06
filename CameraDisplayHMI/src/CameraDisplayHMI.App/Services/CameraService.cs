using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;
using CameraDisplayHMI.App.Config;
using CameraDisplayHMI.App.ViewModels;

namespace CameraDisplayHMI.App.Services
{
    /// <summary>
    /// Gestiona la captura de vídeo de múltiples cámaras y publica frames en el ViewModel.
    /// </summary>
    public sealed class CameraService : IDisposable
    {
        // ----------------- Dependencias -----------------
        private readonly ILogger<CameraService> _logger;
        private readonly IMainViewModel _vm;
        private readonly OpcSettings _settings;

        // ----------------- Estado -----------------
        private readonly ConcurrentDictionary<int, (VideoCapture Capture, CancellationTokenSource Cts, Task Loop)> _captures = new();
        private bool _disposed;

        public CameraService(IMainViewModel vm, IOptions<OpcSettings> options, ILogger<CameraService> logger)
        {
            _vm = vm;
            _logger = logger;
            _settings = options.Value;
        }

        // ============================================================
        // ===============   API PÚBLICA DEL SERVICIO   ===============
        // ============================================================

        /// <summary>
        /// Arranca capturas para los índices configurados; si no hay, intenta detectar una cámara disponible.
        /// </summary>
        public void Start()
        {
            var indicesConfig = _settings.CameraIndices ?? Array.Empty<int>();
            int[] indices = indicesConfig.Length > 0 ? indicesConfig : ProbeAvailableCameras(6);

            if (indices.Length == 0)
            {
                _logger.LogError("No se detectan cámaras disponibles. No se iniciará ninguna captura.");
                return;
            }

            foreach (var index in indices.Distinct())
            {
                _ = StartCaptureAsync(index, _settings.TargetFps);
            }
        }

        /// <summary>
        /// Detiene todas las capturas activas y limpia recursos.
        /// </summary>
        public void Stop()
        {
            foreach (var kv in _captures.ToArray())
            {
                StopCapture(kv.Key);
            }
        }

        /// <summary>
        /// Reinicia todas las capturas según la configuración actual.
        /// </summary>
        public void Restart()
        {
            Stop();
            Start();
        }

        // ============================================================
        // =====================   CAPTURAS   =========================
        // ============================================================

        private async Task StartCaptureAsync(int cameraIndex, int targetFps)
        {
            if (_captures.ContainsKey(cameraIndex))
                return;

            if (!TryOpenCapture(cameraIndex, out var capture, out var backend))
            {
                _logger.LogWarning("Cámara {Index}: no se pudo abrir con DSHOW ni MSMF", cameraIndex);
                return;
            }

            ConfigureCapture(capture, targetFps);
            var cts = new CancellationTokenSource();

            var loop = CaptureLoopAsync(cameraIndex, capture, cts, targetFps);
            _captures[cameraIndex] = (capture, cts, loop);

            _logger.LogInformation("Cámara {Index} iniciada. Backend={Backend}, FPS objetivo={Fps}", cameraIndex, backend, targetFps);

            // opcional: esperar un poco por si hay error temprano
            await Task.Delay(50);
        }

        private void StopCapture(int cameraIndex)
        {
            if (_captures.TryRemove(cameraIndex, out var ctx))
            {
                try { ctx.Cts.Cancel(); } catch { /* ignore */ }
                try { ctx.Loop?.Wait(250); } catch { /* ignore */ }
                ReleaseCapture(ctx.Capture);
                _logger.LogInformation("Cámara {Index} detenida", cameraIndex);
            }
        }

        private async Task CaptureLoopAsync(int cameraIndex, VideoCapture capture, CancellationTokenSource cts, int targetFps)
        {
            var delayMs = Math.Max(1, 1000 / Math.Max(1, targetFps));
            using var mat = new Mat();

            int consecutiveFails = 0;
            var lastOkTs = DateTime.UtcNow;

            _logger.LogInformation("Loop captura cam {Index} iniciado", cameraIndex);

            while (!cts.IsCancellationRequested && capture.IsOpened())
            {
                try
                {
                    // Grab/Retrieve suele ir mejor que Read() según backend
                    if (!capture.Grab())
                    {
                        consecutiveFails++;
                    }
                    else if (capture.Retrieve(mat) && !mat.Empty())
                    {
                        consecutiveFails = 0;
                        lastOkTs = DateTime.UtcNow;

                        BitmapSource bmp = mat.ToBitmapSource();
                        bmp.Freeze();

                        // Publica siempre; el VM decide si mostrar según SelectedCameraIndex
                        OpcUaHelper.SafeUi(() => _vm.UpdateFrame(cameraIndex, bmp));
                    }
                    else
                    {
                        consecutiveFails++;
                    }

                    if (consecutiveFails > 0 && consecutiveFails % 30 == 0)
                        _logger.LogWarning("Cam {Index}: {Fails} lecturas fallidas consecutivas", cameraIndex, consecutiveFails);

                    // Watchdog: sin frames válidos durante 5s → reiniciar
                    if ((DateTime.UtcNow - lastOkTs).TotalSeconds > 5)
                    {
                        _logger.LogError("Cam {Index}: sin frames válidos > 5s. Reiniciando captura.", cameraIndex);
                        break;
                    }

                    await Task.Delay(delayMs, cts.Token);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error en loop de captura cam {Index}", cameraIndex);
                    await Task.Delay(200, cts.Token);
                }
            }

            ReleaseCapture(capture);

            // Reinicio automático si no fue cancelación explícita
            if (!cts.IsCancellationRequested)
            {
                _logger.LogInformation("Reintentando cam {Index} en 1s…", cameraIndex);
                try { await Task.Delay(1000, CancellationToken.None); } catch { }
                _ = StartCaptureAsync(cameraIndex, targetFps);
            }
        }

        // ============================================================
        // ===================   UTILIDADES VIDEO   ===================
        // ============================================================

        /// <summary>
        /// Intenta abrir una cámara con backends comunes en Windows (DSHOW → MSMF).
        /// </summary>
        private bool TryOpenCapture(int cameraIndex, out VideoCapture capture, out string backendUsed)
        {
            // 1) DirectShow
            capture = new VideoCapture(cameraIndex, VideoCaptureAPIs.DSHOW);
            if (capture.IsOpened())
            {
                backendUsed = "DSHOW";
                return true;
            }
            capture.Dispose();

            // 2) Media Foundation
            capture = new VideoCapture(cameraIndex, VideoCaptureAPIs.MSMF);
            if (capture.IsOpened())
            {
                backendUsed = "MSMF";
                return true;
            }
            capture.Dispose();

            backendUsed = "NONE";
            return false;
        }

        /// <summary>
        /// Ajusta propiedades básicas de la captura (FPS y resolución típica HD si procede).
        /// </summary>
        private void ConfigureCapture(VideoCapture capture, int targetFps)
        {
            try
            {
                // No todos los drivers aceptan estos set; se ignoran silenciosamente si no aplican.
                capture.Set(VideoCaptureProperties.Fps, targetFps);
                capture.Set(VideoCaptureProperties.FrameWidth, 1280);
                capture.Set(VideoCaptureProperties.FrameHeight, 720);
                // MJPG suele dar mejor rendimiento si la webcam lo soporta
                capture.Set(VideoCaptureProperties.FourCC, FourCC.FromString("MJPG"));
            }
            catch { /* ignore */ }
        }

        /// <summary>
        /// Libera de forma segura una instancia de VideoCapture.
        /// </summary>
        private void ReleaseCapture(VideoCapture capture)
        {
            try { capture?.Release(); } catch { /* ignore */ }
            try { capture?.Dispose(); } catch { /* ignore */ }
        }

        /// <summary>
        /// Busca índices de cámaras disponibles intentando abrirlos.
        /// </summary>
        private int[] ProbeAvailableCameras(int maxToProbe = 6)
        {
            var found = new List<int>();

            for (int i = 0; i < maxToProbe; i++)
            {
                if (TryOpenCapture(i, out var cap, out var backend))
                {
                    found.Add(i);
                    _logger.LogInformation("Detectada cámara index {Index} (backend {Backend})", i, backend);
                    ReleaseCapture(cap);
                }
            }

            return found.ToArray();
        }

        // ============================================================
        // ===================   DISPOSE / STOP   =====================
        // ============================================================

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
