using System.Runtime.InteropServices;
using PDF2MD.App.Services;

namespace PDF2MD.App;

public static class Program
{
    private const int ATTACH_PARENT_PROCESS = -1;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    public static int Main(string[] args)
    {
        // Direct CLI / registry commands
        if (args.Length > 0 &&
            (args[0].Equals("--cli", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("--registrar", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("--remover-registro", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("--help", StringComparison.OrdinalIgnoreCase) ||
             args[0].Equals("-h", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(ATTACH_PARENT_PROCESS);
            return CliRunner.RunAsync(args).GetAwaiter().GetResult();
        }

        // Documentation screenshot capture helper (isolated in-memory config, never touches user config)
        if (args.Length >= 2 && args[0].Equals("--capture-docs", StringComparison.OrdinalIgnoreCase))
        {
            var docApp = new App(captureDocsDir: args[1]);
            docApp.InitializeComponent();
            return docApp.Run();
        }

        bool startInTray = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        bool fromShell = args.Any(a => a.Equals("--shell", StringComparison.OrdinalIgnoreCase));
        var incomingPaths = args.Where(a => !a.StartsWith('-')).ToList();

        using var mutex = new Mutex(true, ShellIntegrationService.MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            var payload = new SingleInstancePayload
            {
                ShowWindow = !startInTray,
                AutoConvert = fromShell && incomingPaths.Count > 0,
                Paths = incomingPaths
            };
            ShellIntegrationService.TrySendToExistingInstance(payload);
            return 0;
        }

        var app = new App(startInTray, fromShell, incomingPaths);
        app.InitializeComponent();
        return app.Run();
    }
}
