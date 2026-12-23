using System.Collections.Concurrent;
using System.IO;

namespace PDF2MD.App.Services;

public sealed class FolderWatcherService : IDisposable
{
    private FileSystemWatcher? _watcher;
    private readonly ConcurrentDictionary<string, DateTime> _pending = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private bool _paused;

    public event Action<string>? PdfReadyForConversion;
    public bool IsRunning => _watcher != null && !_paused;
    public bool IsPaused => _paused;
    public string WatchedFolder { get; private set; } = string.Empty;

    public void Start(string folder, bool includeSubfolders)
    {
        Stop();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;

        WatchedFolder = folder;
        _paused = false;
        _cts = new CancellationTokenSource();

        _watcher = new FileSystemWatcher(folder)
        {
            Filter = "*.*",
            IncludeSubdirectories = includeSubfolders,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
            EnableRaisingEvents = true
        };

        _watcher.Created += OnFileEvent;
        _watcher.Changed += OnFileEvent;
        _watcher.Renamed += OnRenamedEvent;

        _ = ProcessPendingLoopAsync(_cts.Token);
    }

    public void SetPaused(bool paused) => _paused = paused;

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        if (_watcher != null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnFileEvent;
            _watcher.Changed -= OnFileEvent;
            _watcher.Renamed -= OnRenamedEvent;
            _watcher.Dispose();
            _watcher = null;
        }
        _pending.Clear();
    }

    public static List<string> FindUnconvertedPdfs(string folder, bool includeSubfolders, DateTime? modifiedAfterUtc = null)
    {
        var list = new List<string>();
        if (!Directory.Exists(folder)) return list;

        var opt = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var pdf in Directory.EnumerateFiles(folder, "*.pdf", opt))
        {
            if (modifiedAfterUtc.HasValue && File.GetLastWriteTimeUtc(pdf) <= modifiedAfterUtc.Value)
                continue;

            var mdPath = Path.ChangeExtension(pdf, ".md");
            if (!File.Exists(mdPath))
                list.Add(pdf);
        }
        return list;
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (_paused) return;
        if (e.FullPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            _pending[e.FullPath] = DateTime.UtcNow;
    }

    private void OnRenamedEvent(object sender, RenamedEventArgs e)
    {
        if (_paused) return;
        if (e.FullPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            _pending[e.FullPath] = DateTime.UtcNow;
    }

    private async Task ProcessPendingLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(800, ct);
                if (_paused) continue;

                var now = DateTime.UtcNow;
                foreach (var kv in _pending.ToArray())
                {
                    // Debounce 1.2s after last write event
                    if ((now - kv.Value).TotalMilliseconds < 1200) continue;

                    if (!File.Exists(kv.Key))
                    {
                        _pending.TryRemove(kv.Key, out _);
                        continue;
                    }

                    if (await IsFileStableAndUnlockedAsync(kv.Key, ct))
                    {
                        _pending.TryRemove(kv.Key, out _);
                        PdfReadyForConversion?.Invoke(kv.Key);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch { }
        }
    }

    private static async Task<bool> IsFileStableAndUnlockedAsync(string path, CancellationToken ct)
    {
        try
        {
            long size1 = new FileInfo(path).Length;
            if (size1 == 0) return false;

            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                // Acquired exclusive read — not being written anymore
            }

            await Task.Delay(350, ct);
            long size2 = new FileInfo(path).Length;
            return size1 == size2 && size2 > 0;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => Stop();
}
