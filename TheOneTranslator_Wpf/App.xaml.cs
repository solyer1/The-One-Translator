using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TheOneTranslator.Core;
using TheOneTranslator.Services;
using TheOneTranslator.Views;

namespace TheOneTranslator;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private static readonly CancellationTokenSource _ipcServerCts = new();
    public static readonly List<string> InitialImageFiles = new();

    public static void LogLifecycle(string message)
    {
        try
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app_lifecycle.log");
            File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
        }
        catch { }
    }

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            LogLifecycle($"[UNHANDLED DOMAIN] {e.ExceptionObject}");
        };
        DispatcherUnhandledException += (s, e) =>
        {
            LogLifecycle($"[UNHANDLED DISPATCHER] {e.Exception}");
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            LogLifecycle($"[UNOBSERVED TASK] {e.Exception}");
            e.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            var current = Process.GetCurrentProcess();
            var existing = Process.GetProcessesByName(current.ProcessName)
                .FirstOrDefault(p => p.Id != current.Id);

            if (existing != null)
            {
                // An instance is already running!
                // Forward command line arguments (e.g. image path from "Open with")
                if (e.Args.Length > 0)
                {
                    SingleInstanceIpcService.TrySendToExistingInstance(e.Args);
                }

                // Bring existing instance to foreground
                NativeMethods.BringExistingInstanceToForeground(current.ProcessName);

                Shutdown();
                return;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error checking existing process: {ex.Message}");
        }

        // Collect initial files passed on cold startup
        if (e.Args.Length > 0)
        {
            foreach (var arg in e.Args)
            {
                if (File.Exists(arg) && ShellIntegrationService.IsImageFile(arg))
                {
                    InitialImageFiles.Add(arg);
                }
            }
        }

        // Register Windows Explorer context menu & Open With integration silently
        Task.Run(() =>
        {
            try
            {
                ShellIntegrationService.Register();
            }
            catch { }
        });

        // Start IPC server to listen for new files passed from future "Open with" clicks
        SingleInstanceIpcService.StartServer(OnArgsReceivedFromClient, _ipcServerCts.Token);

        base.OnStartup(e);
    }

    private void OnArgsReceivedFromClient(string[] args)
    {
        var imageFiles = args
            .Where(a => !string.IsNullOrWhiteSpace(a) && File.Exists(a) && ShellIntegrationService.IsImageFile(a))
            .ToList();

        Dispatcher.Invoke(() =>
        {
            var mainWin = MainWindow as MainWindow;
            if (mainWin != null)
            {
                if (imageFiles.Count > 0)
                {
                    mainWin.OpenImageLensStudio(imageFiles);
                }
                else
                {
                    if (mainWin.WindowState == WindowState.Minimized)
                    {
                        mainWin.WindowState = WindowState.Normal;
                    }
                    mainWin.Activate();
                }
            }
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _ipcServerCts.Cancel();
        }
        catch { }

        base.OnExit(e);
    }
}
