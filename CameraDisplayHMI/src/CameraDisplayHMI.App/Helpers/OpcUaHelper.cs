using System;
using System.Linq;
using System.Windows;
using Opc.Ua;
using Opc.Ua.Client;

namespace CameraDisplayHMI.App.Services
{
    public static class OpcUaHelper
    {
        /// <summary>
        /// Devuelve el endpoint None/None (sin seguridad) si existe; si no, null.
        /// </summary>
        public static EndpointDescription? FindNoneNoneEndpoint(string endpointUrl, int discoveryTimeoutMs = 10000)
        {
            try
            {
                using (var client = DiscoveryClient.Create(new Uri(endpointUrl)))
                {
                    client.OperationTimeout = discoveryTimeoutMs;
                    var endpoints = client.GetEndpoints(null).ToList();

                    return endpoints
                        .FirstOrDefault(ep => ep.SecurityPolicyUri == SecurityPolicies.None &&
                                              ep.SecurityMode == MessageSecurityMode.None);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error descubriendo endpoints: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Convierte valores (OPC) a int. Acepta numéricos y DateTime como “segundos Epoch”.
        /// </summary>
        public static bool TryConvertToInt(object? value, out int result)
        {
            try
            {
                if (value is IConvertible c)
                {
                    result = Convert.ToInt32(c, System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                }

                if (value is DateTime dt)
                {
                    result = checked((int)(dt.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds);
                    return true;
                }
            }
            catch { /* ignore */ }

            result = default;
            return false;
        }

        /// <summary>
        /// Ejecuta una acción en el hilo de UI (WPF Dispatcher) de forma segura.
        /// </summary>
        public static void SafeUi(Action action)
        {
            var app = Application.Current;
            if (app == null)
            {
                action();
                return;
            }

            if (app.Dispatcher.CheckAccess())
                action();
            else
                app.Dispatcher.Invoke(action);
        }
    }
}
