using DeskBox.Models;
using DeskBox.Services;

namespace DeskBox.ViewModels;

/// <summary>
/// Virtual group mode: the widget references files by absolute path
/// (<see cref="WidgetConfig.FilePaths"/>) and never moves or copies them, so
/// project files (video edit projects, media) keep their physical location.
/// Desktop files are hidden while referenced and revealed when released, on
/// mode switch, and on application exit.
/// </summary>
public partial class WidgetViewModel
{
    public bool IsVirtualGroup => Config.IsVirtualGroup;

    /// <summary>
    /// True when every path belongs to this widget's virtual references, so a
    /// drag that started here is an in-box reorder rather than an import.
    /// </summary>
    public bool AreAllVirtualReferences(IReadOnlyList<string> paths)
    {
        if (!Config.IsVirtualGroup || paths.Count == 0)
        {
            return false;
        }

        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }

            if (!Config.FilePaths.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Switches virtual group mode, persists it and reloads the item list from
    /// the matching source (referenced paths or the managed folder).
    /// </summary>
    public async Task SetVirtualGroupAsync(bool enabled)
    {
        if (_isDisposed || Config.IsVirtualGroup == enabled)
        {
            return;
        }

        string[] referenced = Config.FilePaths.ToArray();
        Config.IsVirtualGroup = enabled;
        if (enabled && Config.FilePaths.Count == 0)
        {
            // Seed the references from the items currently shown (usually the
            // managed folder's content) so switching an existing box keeps
            // its files visible instead of emptying it. Nothing is moved.
            Config.FilePaths.AddRange(Items
                .Where(item => item is not WidgetStackItem &&
                    !string.IsNullOrWhiteSpace(item.Path))
                .Select(item => item.Path)
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }

        _settingsService.UpdateWidget(Config);
        OnPropertyChanged(nameof(IsVirtualGroup));
        VirtualGroupDesktopVisibility.SetHidden(_settingsService, referenced, hidden: enabled);
        await ConfigureFolderWatchersAsync(CurrentFolderPath);
        if (!string.IsNullOrEmpty(CurrentFolderPath))
        {
            await ReloadFolderContentsAsync(CurrentFolderPath);
        }
    }

    private static string NormalizeVirtualPath(string path) => Path.GetFullPath(path);

    /// <summary>
    /// Records the dropped paths in <see cref="WidgetConfig.FilePaths"/> and
    /// shows them. Nothing is moved; desktop files are hidden in one batch.
    /// </summary>
    private async Task<IReadOnlyList<string>> ImportVirtualPathsAsync(
        IReadOnlyList<string> paths,
        int? preferredManualIndex,
        CancellationToken cancellationToken)
    {
        var added = new List<string>();
        foreach (string path in paths)
        {
            string fullPath;
            try
            {
                fullPath = NormalizeVirtualPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            {
                continue;
            }

            if (Config.FilePaths.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            Config.FilePaths.Add(fullPath);
            added.Add(fullPath);
        }

        if (added.Count == 0)
        {
            return [];
        }

        _settingsService.UpdateWidget(Config);
        VirtualGroupDesktopVisibility.SetHidden(_settingsService, added, hidden: true);
        int? nextIndex = preferredManualIndex;
        using (EnterItemMutationScope())
        {
            foreach (string fullPath in added)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RecordFileAddedAt(fullPath, DateTimeOffset.Now);
                if (await UpsertFolderItemAsync(fullPath, nextIndex) && nextIndex.HasValue)
                {
                    nextIndex++;
                }
            }
        }

        return added;
    }

    /// <summary>
    /// Loads the referenced paths. Entries whose file is currently missing are
    /// skipped for display but stay in <see cref="WidgetConfig.FilePaths"/>, so
    /// a transient disappearance never empties the box.
    /// </summary>
    private async Task<bool> LoadVirtualGroupContentsAsync(
        CancellationToken cancellationToken,
        Action? beforeItemsReplaced)
    {
        var items = new List<WidgetItem>();
        foreach (string path in Config.FilePaths.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            WidgetItem? item = await _fileService.TryCreateWidgetItemAsync(
                path,
                hideShortcutArrowOverlay: _hideShortcutArrowOverlay,
                showImageFilesAsIcons: _showImageFilesAsIcons,
                showFileExtensions: _showFileExtensions,
                hideShortcutExtensionWhenShowingFileExtensions: _hideShortcutExtensionWhenShowingFileExtensions,
                loadIcon: false,
                loadFolderItemCount: false,
                loadShortcutTarget: false,
                includeHidden: true);
            if (item is not null)
            {
                items.Add(item);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (_itemMutationBatchDepth > 0)
        {
            _pendingFolderRefreshAfterBatch = true;
            MarkItemMutationBatchDirty();
            return false;
        }

        ApplyPersistedAddedTimes(items);
        beforeItemsReplaced?.Invoke();
        using (DeferStackDisplayRebuild())
        {
            SyncFolderItems(items);
            SortItems();
        }
        if (_dispatcherQueue is null || _dispatcherQueue.HasThreadAccess)
        {
            EnsureProjectionAndRenderWindowSynchronizedForHydration();
        }

        StartItemHydration();
        return true;
    }

    /// <summary>
    /// Physical delete: sends the real files to the Recycle Bin, then drops
    /// the references of every file that is actually gone.
    /// </summary>
    public async Task<FileDeleteBatchResult> DeleteItemsAsync(
        IEnumerable<WidgetItem> items,
        bool recycle = true,
        IntPtr ownerHandle = default)
    {
        List<WidgetItem> targets = items
            .Where(item => item is not null)
            .Distinct()
            .ToList();
        FileDeleteBatchResult result = await DeleteItemsCoreAsync(targets, recycle, ownerHandle);
        if (Config.IsVirtualGroup)
        {
            string[] gone = targets
                .Select(item => item.Path)
                .Where(path => !File.Exists(path) && !Directory.Exists(path))
                .ToArray();
            if (gone.Length > 0)
            {
                Config.FilePaths.RemoveAll(path =>
                    gone.Contains(path, StringComparer.OrdinalIgnoreCase));
                _settingsService.UpdateWidget(Config, notifySubscribers: false);
            }
        }

        return result;
    }

    /// <summary>
    /// "Move out of box": removes only the references and reveals any desktop
    /// file again. Returns the number of released entries.
    /// </summary>
    private int RemoveVirtualReferences(IEnumerable<string> paths)
    {
        string[] released = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (released.Length == 0)
        {
            return 0;
        }

        Config.FilePaths.RemoveAll(path =>
            released.Contains(path, StringComparer.OrdinalIgnoreCase));
        using (EnterItemMutationScope())
        {
            foreach (string path in released)
            {
                RemoveItemByPath(path);
            }
        }

        RemoveStackMemberOverridePaths(released);
        _settingsService.UpdateWidget(Config, notifySubscribers: false);
        VirtualGroupDesktopVisibility.SetHidden(_settingsService, released, hidden: false);
        return released.Length;
    }

    /// <summary>
    /// Drag-out release: drops the references for the given paths and reveals
    /// desktop files again. Files are never moved.
    /// </summary>
    public int ReleaseVirtualPaths(IEnumerable<string> paths)
    {
        if (!Config.IsVirtualGroup)
        {
            return 0;
        }

        return RemoveVirtualReferences(paths);
    }

    /// <summary>
    /// Temporarily strips the managed Hidden|System pair before an outbound
    /// drag so an Explorer-made copy does not inherit them.
    /// </summary>
    public void PrepareVirtualDragAttributes(IReadOnlyList<string> paths)
    {
        if (!Config.IsVirtualGroup || paths.Count == 0)
        {
            return;
        }

        VirtualGroupDesktopVisibility.ClearForDrag(_settingsService, paths);
    }

    /// <summary>
    /// Re-applies the managed attributes after a drag for every path that is
    /// still referenced (a released reference already restored its original
    /// attributes).
    /// </summary>
    public void RefreshVirtualHiddenState(IEnumerable<string> paths)
    {
        if (!Config.IsVirtualGroup)
        {
            return;
        }

        string[] stillReferenced = paths
            .Where(path => Config.FilePaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (stillReferenced.Length == 0)
        {
            return;
        }

        VirtualGroupDesktopVisibility.SetHidden(_settingsService, stillReferenced, hidden: true);
    }

    /// <summary>
    /// Places released desktop references at the drop point so the revealed
    /// icons do not jump to Explorer's automatic slot.
    /// </summary>
    public void PlaceReleasedDesktopIcons(
        IReadOnlyList<string> paths,
        int screenX,
        int screenY)
    {
        if (paths.Count == 0)
        {
            return;
        }

        _organizerService.DesktopIconPositions?.PlaceDesktopIconsAtPointAsync(
            paths,
            screenX,
            screenY);
    }

    /// <summary>Keeps the stored reference in step with a physical rename.</summary>
    private void UpdateVirtualReference(string oldPath, string newPath)
    {
        if (!Config.IsVirtualGroup)
        {
            return;
        }

        int index = Config.FilePaths.FindIndex(
            path => string.Equals(path, oldPath, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return;
        }

        Config.FilePaths[index] = newPath;
        _settingsService.UpdateWidget(Config, notifySubscribers: false);
    }
}
