using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace PDF2MD.App.Services;

public enum ContextMenuState
{
    NotRegistered,
    RegisteredCurrentPath,
    RegisteredDifferentPath
}

public sealed class SingleInstancePayload
{
    public bool ShowWindow { get; set; } = true;
    public bool AutoConvert { get; set; } = false;
    public List<string> Paths { get; set; } = new();
}

public static class ShellIntegrationService
{
    public const string PipeName = "PDF2MD_SingleInstance_Pipe_v2";
    public const string MutexName = "Local\\PDF2MD_SingleInstance_Mutex_v2";

    private const string PdfMenuKey = @"Software\Classes\SystemFileAssociations\.pdf\shell\PDF2MD";
    private const string DirMenuKey = @"Software\Classes\Directory\shell\PDF2MD";
    private const string DirBgMenuKey = @"Software\Classes\Directory\Background\shell\PDF2MD";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "PDF2MD";

    public static string GetCurrentExePath() =>
        Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";

    public static ContextMenuState GetContextMenuState()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{PdfMenuKey}\command");
            var cmd = key?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(cmd)) return ContextMenuState.NotRegistered;

            var exe = GetCurrentExePath();
            return cmd.Contains(exe, StringComparison.OrdinalIgnoreCase)
                ? ContextMenuState.RegisteredCurrentPath
                : ContextMenuState.RegisteredDifferentPath;
        }
        catch
        {
            return ContextMenuState.NotRegistered;
        }
    }

    public static void RegisterContextMenu()
    {
        var exe = GetCurrentExePath();
        if (string.IsNullOrWhiteSpace(exe)) return;

        // .pdf files
        using (var k = Registry.CurrentUser.CreateSubKey(PdfMenuKey))
        {
            k.SetValue(null, "Converter para Markdown (PDF2MD)");
            k.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = k.CreateSubKey("command");
            cmd.SetValue(null, $"\"{exe}\" --shell \"%1\"");
        }

        // Folders
        using (var k = Registry.CurrentUser.CreateSubKey(DirMenuKey))
        {
            k.SetValue(null, "Converter PDFs desta pasta para Markdown");
            k.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = k.CreateSubKey("command");
            cmd.SetValue(null, $"\"{exe}\" --shell \"%1\"");
        }

        // Folder background
        using (var k = Registry.CurrentUser.CreateSubKey(DirBgMenuKey))
        {
            k.SetValue(null, "Converter PDFs desta pasta para Markdown");
            k.SetValue("Icon", $"\"{exe}\",0");
            using var cmd = k.CreateSubKey("command");
            cmd.SetValue(null, $"\"{exe}\" --shell \"%V\"");
        }
    }

    public static void UnregisterContextMenu()
    {
        TryDeleteKeyTree(PdfMenuKey);
        TryDeleteKeyTree(DirMenuKey);
        TryDeleteKeyTree(DirBgMenuKey);
    }

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            var val = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch { return false; }
    }

    public static void SetStartupEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = GetCurrentExePath();
                key.SetValue(RunValueName, $"\"{exe}\" --tray");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    public static bool TrySendToExistingInstance(SingleInstancePayload payload)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1200);
            var json = JsonSerializer.Serialize(payload);
            var bytes = Encoding.UTF8.GetBytes(json);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void StartPipeServer(Action<SingleInstancePayload> onMessage, CancellationToken ct)
    {
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var ms = new MemoryStream();
                    await server.CopyToAsync(ms, ct);
                    var json = Encoding.UTF8.GetString(ms.ToArray());
                    var payload = JsonSerializer.Deserialize<SingleInstancePayload>(json);
                    if (payload != null)
                        onMessage(payload);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(200, ct);
                }
            }
        }, ct);
    }

    private static void TryDeleteKeyTree(string subKey)
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false); } catch { }
    }
}
