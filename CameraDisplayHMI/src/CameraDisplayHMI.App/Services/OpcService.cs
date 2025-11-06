using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using CameraDisplayHMI.App.Config;
using CameraDisplayHMI.App.ViewModels;

namespace CameraDisplayHMI.App.Services
{
    /// <summary>
    /// Cliente OPC UA que lee un NodeId y mapea su valor a una cámara (0..N-1).
    /// Cambia automáticamente a simulación 0→1→2 si no puede conectar.
    /// </summary>
    public sealed class OpcService : IDisposable
    {
        // ----------------- Dependencias -----------------
        private readonly ILogger<OpcService> _log;
        private readonly IMainViewModel _vm;          // ViewModel (m para escribir en la UI → ahora _vm, claro y explícito)
        private readonly OpcSettings _settings;

        // ----------------- Estado OPC -----------------
        private ApplicationConfiguration? _appConfig;
        private Session? _session;
        private Subscription? _subscription;
        private MonitoredItem? _monitoredItem;

        // ----------------- Estado de notificaciones -----------------
        private object? _lastValue;
        private DateTime _lastTimestamp;

        // ----------------- Simulación -----------------
        private CancellationTokenSource? _simCts;
        private Task? _simTask;

        // ----------------- Ciclo de vida -----------------
        private bool _disposed;

        public OpcService(IMainViewModel vm, IOptions<OpcSettings> options, ILogger<OpcService> log)
        {
            _vm = vm;
            _log = log;
            _settings = options.Value;
        }

        // ============================================================
        // ===============   API PÚBLICA DEL SERVICIO   ===============
        // ============================================================

        public async Task ConnectAsync(CancellationToken ct = default)
        {
            try
            {
                _appConfig = BuildApplicationConfiguration();
                var endpoint = await BuildConfiguredEndpointAsync(_settings.OpcUaEndpoint, _appConfig!, ct);

                _session = await TryCreateSessionAsync(_appConfig!, endpoint, ct);
                if (_session == null)
                {
                    _log.LogWarning("No se pudo crear la sesión OPC UA. Activando simulación.");
                    StartSimulation(periodMs: 10000);
                    return;
                }

                _log.LogInformation("Sesión OPC UA creada. Endpoint: {Endpoint}", _settings.OpcUaEndpoint);

                await CreateSubscriptionAsync(_session, _settings, ct);
                await AddMonitoredItemAsync(_session, _subscription!, _settings.NodeId, _settings.SamplingIntervalMs, ct);

                // Lectura inicial para reflejar estado en la UI
                ReadOnceAndUpdateUi(_session, _settings.NodeId);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Error conectando al servidor OPC UA. Activando simulación.");
                StartSimulation(periodMs: 10000);
            }
        }

        public async Task DisconnectAsync()
        {
            try
            {
                StopSimulation();

                if (_subscription != null)
                {
                    if (_monitoredItem != null)
                        _monitoredItem.Notification -= OnDataChanged;

                    try { _subscription.Delete(true); } catch { /* ignore */ }
                    try { _session?.RemoveSubscription(_subscription); } catch { /* ignore */ }
                    _subscription = null;
                    _monitoredItem = null;
                }

                if (_session != null)
                {
                    try { await Task.Run(() => _session.Close()).ConfigureAwait(false); } catch { /* ignore */ }
                    _session.Dispose();
                    _session = null;
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Error durante la desconexión OPC UA");
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { DisconnectAsync().GetAwaiter().GetResult(); } catch { /* ignore */ }
        }

        // ============================================================
        // ====================   CONFIGURACIÓN   =====================
        // ============================================================

        private ApplicationConfiguration BuildApplicationConfiguration()
        {
            var cfg = new ApplicationConfiguration
            {
                ApplicationName = "CameraDisplayHMI",
                ApplicationUri = $"urn:{Utils.GetHostName()}:CameraDisplayHMI",
                ApplicationType = ApplicationType.Client,

                SecurityConfiguration = new SecurityConfiguration
                {
                    // Para entornos sin seguridad (None/None) esto no es crítico.
                    // Si usas seguridad, asegúrate de tener .der + .pfx en pki\own\{certs,private}
                    ApplicationCertificate = new CertificateIdentifier
                    {
                        StoreType = "Directory",
                        StorePath = "pki/own",
                        SubjectName = "CN=CameraDisplayHMI, O=MyOrg, DC=localhost"
                    },
                    TrustedPeerCertificates = new CertificateTrustList { StoreType = "Directory", StorePath = "pki/trusted" },
                    RejectedCertificateStore = new CertificateTrustList { StoreType = "Directory", StorePath = "pki/rejected" },
                    AutoAcceptUntrustedCertificates = true,
                    AddAppCertToTrustedStore = true
                },

                TransportConfigurations = new TransportConfigurationCollection(),
                TransportQuotas = new TransportQuotas { OperationTimeout = 15000 },   // 15 s operación
                ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 }, // 60 s
                DisableHiResClock = false
            };

            cfg.CertificateValidator = new CertificateValidator();
            cfg.CertificateValidator.Update(cfg);

            return cfg;
        }

        private async Task<ConfiguredEndpoint> BuildConfiguredEndpointAsync(
            string endpointUrl,
            ApplicationConfiguration appConfig,
            CancellationToken ct)
        {
            // Descubre y fuerza endpoint sin seguridad (None/None)
            var endpointDescription = OpcUaHelper.FindNoneNoneEndpoint(endpointUrl, discoveryTimeoutMs: 10000);
            if (endpointDescription == null)
                throw new InvalidOperationException("El servidor no ofrece un endpoint sin seguridad (None/None).");

            var endpointConfiguration = EndpointConfiguration.Create(appConfig);
            endpointConfiguration.OperationTimeout = 30000; // operaciones de canal, 30 s

            var endpoint = new ConfiguredEndpoint(null, endpointDescription, endpointConfiguration);
            await Task.CompletedTask;
            return endpoint;
        }

        private async Task<Session?> TryCreateSessionAsync(
            ApplicationConfiguration appConfig,
            ConfiguredEndpoint endpoint,
            CancellationToken ct)
        {
            _log.LogInformation("Creando sesión OPC UA...");

            // SDK 1.4.x → 7 parámetros. Mantengo esta firma para tu solución actual.
            var createTask = Session.Create(
                appConfig,
                endpoint,
                updateBeforeConnect: false,
                sessionName: "CameraDisplayHMI.Session",
                sessionTimeout: 60000, // uint en 1.5.x → 60000u
                new UserIdentity(new AnonymousIdentityToken()),
                preferredLocales: null
            );

            // Si actualizas el SDK a 1.5.x, usa esta firma:
            // var createTask = Session.Create(appConfig, endpoint, "CameraDisplayHMI.Session", 60000u, new UserIdentity(new AnonymousIdentityToken()), null);

            // Timeout por software (por si la red cuelga)
            var completed = await Task.WhenAny(createTask, Task.Delay(TimeSpan.FromSeconds(30), ct));
            if (completed != createTask)
                throw new TimeoutException("Timeout creando la sesión OPC UA (>30 s).");

            // Propaga excepción real si la hubo
            var session = await createTask;
            session.OperationTimeout = 20000; // 20 s para peticiones
            session.KeepAlive += (_, a) => _log.LogDebug("KeepAlive: {Status} {Time}", a.Status, DateTime.Now.ToString("HH:mm:ss"));

            return session;
        }

        // ============================================================
        // ====================   SUSCRIPCIÓN   =======================
        // ============================================================

        private async Task CreateSubscriptionAsync(Session session, OpcSettings settings, CancellationToken ct)
        {
            _subscription = new Subscription(session.DefaultSubscription)
            {
                DisplayName = "CamSwitchSub",
                PublishingInterval = settings.PublishingIntervalMs,
                KeepAliveCount = 10,
                LifetimeCount = 100,
                MaxNotificationsPerPublish = 1000,
                PublishingEnabled = true,
                Priority = 0
            };

            session.AddSubscription(_subscription);
            _subscription.Create();

            _log.LogInformation("Suscripción creada (Pub={Pub} ms)", settings.PublishingIntervalMs);
            await Task.CompletedTask;
        }

        private async Task AddMonitoredItemAsync(Session session, Subscription subscription, string nodeIdStr, int samplingMs, CancellationToken ct)
        {
            var nodeId = NodeId.Parse(nodeIdStr);

            _monitoredItem = new MonitoredItem
            {
                StartNodeId = nodeId,
                AttributeId = Attributes.Value,
                DisplayName = $"Watch:{nodeIdStr}",
                SamplingInterval = samplingMs,
                QueueSize = 10,
                DiscardOldest = true,
                MonitoringMode = MonitoringMode.Reporting,
                Filter = new DataChangeFilter
                {
                    Trigger = DataChangeTrigger.StatusValue,
                    DeadbandType = (uint)DeadbandType.None,
                    DeadbandValue = 0
                }
            };

            _monitoredItem.Notification += OnDataChanged;
            subscription.AddItem(_monitoredItem);
            subscription.ApplyChanges();

            _log.LogInformation("MonitoredItem añadido NodeId={NodeId}, Sample={Sample} ms", nodeIdStr, samplingMs);
            await Task.CompletedTask;
        }

        private void ReadOnceAndUpdateUi(Session session, string nodeIdStr)
        {
            try
            {
                var nodeId = NodeId.Parse(nodeIdStr);
                var dv = session.ReadValue(nodeId);
                LogDataValue("INIT", dv);
                UpdateUiFromDataValue(dv);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Fallo lectura inicial");
            }
        }

        // ============================================================
        // ===================   HANDLERS / UI   ======================
        // ============================================================

        private void OnDataChanged(MonitoredItem item, MonitoredItemNotificationEventArgs e)
        {
            try
            {
                foreach (var dv in item.DequeueValues())
                {
                    if (!StatusCode.IsGood(dv.StatusCode))
                        continue;

                    LogDataValue("NOTIFY", dv);

                    if (!Equals(_lastValue, dv.Value) || dv.SourceTimestamp != _lastTimestamp)
                    {
                        _lastValue = dv.Value;
                        _lastTimestamp = dv.SourceTimestamp;
                        _log.LogDebug("Cambio detectado en valor o timestamp");
                    }

                    UpdateUiFromDataValue(dv);
                }
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Excepción en OnDataChanged");
            }
        }

        private void UpdateUiFromDataValue(DataValue dv)
        {
            // 1) Convertimos a entero (admite DateTime como fallback)
            if (!OpcUaHelper.TryConvertToInt(dv?.Value, out var valueInt))
            {
                // Valor no convertible: solo mostramos depuración
                OpcUaHelper.SafeUi(() =>
                {
                    _vm.OpcDebug = $"Val={dv?.Value} Ts={dv?.SourceTimestamp:HH:mm:ss.fff} Status={dv?.StatusCode}";
                });
                return;
            }

            // 2) Elegimos cámara
            var cams = _settings.CameraIndices ?? Array.Empty<int>();
            if (cams.Length == 0)
            {
                OpcUaHelper.SafeUi(() =>
                {
                    _vm.OpcDebug = $"Val={valueInt} (sin CameraIndices configurado)";
                });
                return;
            }

            var cameraIdx = cams[Math.Abs(valueInt % cams.Length)];

            // 3) Actualizamos la UI (siempre en Dispatcher)
            OpcUaHelper.SafeUi(() =>
            {
                _vm.SelectedCameraIndex = cameraIdx;
                _vm.OpcDebug = $"Val={valueInt} Cam={cameraIdx} Ts={dv.SourceTimestamp:HH:mm:ss.fff} Status={dv.StatusCode}";
            });
        }

        private void LogDataValue(string prefix, DataValue dv)
        {
            _log.LogInformation("{Prefix} Valor={Val} Tipo={Type} Ts={Ts} Status={Status}",
                prefix, dv.Value, dv.Value?.GetType().Name, dv.SourceTimestamp, dv.StatusCode);
        }

        // ============================================================
        // =====================   SIMULACIÓN   =======================
        // ============================================================

        private void StartSimulation(int periodMs = 10000)
        {
            if (_simCts != null) return; // ya corriendo

            _simCts = new CancellationTokenSource();
            var ct = _simCts.Token;

            _log.LogWarning("Activando simulación OPC: 0 → 1 → 2 (periodo {Period} ms)", periodMs);

            _simTask = Task.Run(async () =>
            {
                int v = 0;
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var dv = new DataValue
                        {
                            Value = v,
                            StatusCode = StatusCodes.Good,
                            SourceTimestamp = DateTime.UtcNow
                        };

                        LogDataValue("SIM", dv);
                        UpdateUiFromDataValue(dv);

                        v = (v + 1) % 3; // 0 → 1 → 2 → 0
                        await Task.Delay(periodMs, ct);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        _log.LogError(ex, "Error en simulación OPC");
                        await Task.Delay(500, ct);
                    }
                }
            }, ct);
        }

        private void StopSimulation()
        {
            try { _simCts?.Cancel(); } catch { /* ignore */ }
            _simTask = null;
            _simCts?.Dispose();
            _simCts = null;
            _log.LogInformation("Simulación OPC detenida");
        }
    }
}
