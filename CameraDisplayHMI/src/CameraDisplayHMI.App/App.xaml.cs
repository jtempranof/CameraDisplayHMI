using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Windows;
using CameraDisplayHMI.App.Config;
using CameraDisplayHMI.App.Services;
using CameraDisplayHMI.App.ViewModels;

namespace CameraDisplayHMI.App
{
    public partial class App : Application
    {
        public static IHost HostApp { get; private set; } = null!;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            HostApp = new HostBuilder()
                .ConfigureAppConfiguration(cfg =>
                {
                    cfg.SetBasePath(Directory.GetCurrentDirectory())
                       .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
                })
                .ConfigureLogging(builder =>
                {
                    builder.ClearProviders();
                    builder.AddConsole();
                    builder.AddDebug();
                })
                .ConfigureServices((ctx, services) =>
                {
                    services.Configure<OpcSettings>(ctx.Configuration.GetSection("OpcSettings"));

                    services.AddSingleton<IMainViewModel, MainViewModel>();
                    services.AddSingleton<CameraService>();
                    services.AddSingleton<OpcService>();

                    services.AddSingleton<MainWindow>(sp =>
                    {
                        var w = new MainWindow
                        {
                            DataContext = sp.GetRequiredService<IMainViewModel>()
                        };
                        return w;
                    });
                })
                .Build();

            var mainWindow = HostApp.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();

            // Arranque de servicios (no bloquear UI)
            var camSvc = HostApp.Services.GetRequiredService<CameraService>();
            camSvc.Start(); // arranca captures según CameraIndices (se ajustarán cuando llegue el índice)

            var opcSvc = HostApp.Services.GetRequiredService<OpcService>();
            _ = opcSvc.ConnectAsync(); // fire-and-forget
        }

        protected override async void OnExit(ExitEventArgs e)
        {
            var opc = HostApp.Services.GetService<OpcService>();
            if (opc != null) await opc.DisconnectAsync();

            var cam = HostApp.Services.GetService<CameraService>();
            cam?.Stop();

            if (HostApp != null) await HostApp.StopAsync();
            HostApp?.Dispose();
            base.OnExit(e);
        }
    }
}
