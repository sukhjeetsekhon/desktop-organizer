using System.IO;

namespace DeskOrganizer.Services;

/// <summary>
/// Watches a Folder Portal directory for filesystem changes and invokes a debounced refresh callback.
/// </summary>
public sealed class FolderWatcherService : IDisposable
{
    private readonly Action _onChanged;
    private readonly object _lock = new();
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _debounceCts;
    private bool _disposed;

    public FolderWatcherService(Action onChanged)
    {
        _onChanged = onChanged;
    }

    public string? WatchedPath { get; private set; }

    public void Watch(string? path)
    {
        lock (_lock)
        {
            if (string.Equals(WatchedPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            StopInternal();

            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                WatchedPath = null;
                return;
            }

            try
            {
                var watcher = new FileSystemWatcher(path)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                    IncludeSubdirectories = false,
                    EnableRaisingEvents = true
                };

                watcher.Created += OnFsEvent;
                watcher.Deleted += OnFsEvent;
                watcher.Renamed += OnFsEvent;
                watcher.Changed += OnFsEvent;
                watcher.Error += (_, _) => ScheduleRefresh();

                _watcher = watcher;
                WatchedPath = path;
            }
            catch
            {
                WatchedPath = null;
            }
        }
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e) => ScheduleRefresh();

    private void ScheduleRefresh()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            var token = _debounceCts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(200, token);
                    if (!token.IsCancellationRequested)
                    {
                        _onChanged();
                    }
                }
                catch (OperationCanceledException)
                {
                    // Debounced
                }
            }, token);
        }
    }

    private void StopInternal()
    {
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _debounceCts = null;

        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            StopInternal();
        }
    }
}
