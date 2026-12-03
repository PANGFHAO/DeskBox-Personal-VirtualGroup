using DeskBox.Models;
using DeskBox.Platform;

namespace DeskBox.Services;

/// <summary>
/// Hides and reveals desktop files referenced by virtual group widgets. Only
/// direct children of the user/public desktop are touched; files elsewhere
/// are merely referenced and keep their attributes.
///
/// While a file is referenced it carries Hidden|System, so the desktop stays
/// clean even when Explorer is set to show hidden items (the default "hide
/// protected operating system files" keeps system entries invisible). The
/// exact pre-hide attribute flags are recorded in settings and restored when
/// the reference is released.
/// </summary>
internal static class VirtualGroupDesktopVisibility
{
    private const FileAttributes ManagedMask =
        FileAttributes.Hidden | FileAttributes.System;

    internal static bool IsOnDesktop(string path)
    {
        try
        {
            string? parent = Path.GetDirectoryName(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(parent))
            {
                return false;
            }

            (string userDesktop, string publicDesktop) = FileService.GetDesktopPaths();
            return SamePath(parent, userDesktop) || SamePath(parent, publicDesktop);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// Sets or clears the managed Hidden|System pair on every desktop path in
    /// <paramref name="paths"/> and refreshes the desktop once for the batch.
    /// The recorded original attributes are the source of truth for restore.
    /// </summary>
    internal static void SetHidden(
        SettingsService settingsService,
        IEnumerable<string> paths,
        bool hidden,
        bool force = false)
    {
        Dictionary<string, int> originals =
            settingsService.Settings.FileWidget.VirtualGroupOriginalAttributes;
        HashSet<string>? stillReferenced = hidden || force
            ? null
            : CollectReferencedPaths(settingsService);
        bool recordsChanged = false;
        bool attributesChanged = false;
        foreach (string path in paths)
        {
            if (!IsOnDesktop(path))
            {
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            {
                if (originals.Remove(fullPath))
                {
                    recordsChanged = true;
                }

                continue;
            }

            if (!hidden && !force && stillReferenced!.Contains(fullPath))
            {
                // Another virtual box still references this file.
                continue;
            }

            FileAttributes current;
            try
            {
                current = File.GetAttributes(fullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                App.Log($"[VirtualGroup] Attribute read failed hidden={hidden} {ex.GetType().Name}");
                continue;
            }

            FileAttributes target;
            if (hidden)
            {
                if (!originals.ContainsKey(fullPath))
                {
                    originals[fullPath] = (int)(current & ~ManagedMask);
                    recordsChanged = true;
                }

                target = current | ManagedMask;
            }
            else if (originals.TryGetValue(fullPath, out int original))
            {
                target = (FileAttributes)original;
                originals.Remove(fullPath);
                recordsChanged = true;
            }
            else
            {
                target = current & ~ManagedMask;
            }

            if (target == current)
            {
                continue;
            }

            try
            {
                File.SetAttributes(fullPath, target);
                attributesChanged = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                App.Log($"[VirtualGroup] Attribute change failed hidden={hidden} {ex.GetType().Name}");
            }
        }

        if (recordsChanged)
        {
            settingsService.SaveDebounced();
        }

        if (attributesChanged)
        {
            NotifyDesktop();
        }
    }

    /// <summary>
    /// Temporarily removes the managed Hidden|System pair so a drag-out copy
    /// made by Explorer does not inherit them (the copy would otherwise stay
    /// invisible in the target folder). The recorded originals are kept for
    /// the post-drag re-hide or reference release.
    /// </summary>
    internal static void ClearForDrag(SettingsService settingsService, IEnumerable<string> paths)
    {
        Dictionary<string, int> originals =
            settingsService.Settings.FileWidget.VirtualGroupOriginalAttributes;
        bool attributesChanged = false;
        foreach (string path in paths)
        {
            if (!IsOnDesktop(path))
            {
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!originals.ContainsKey(fullPath))
            {
                continue;
            }

            try
            {
                if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
                {
                    continue;
                }

                FileAttributes current = File.GetAttributes(fullPath);
                FileAttributes target = current & ~ManagedMask;
                if (target != current)
                {
                    File.SetAttributes(fullPath, target);
                    attributesChanged = true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                App.Log($"[VirtualGroup] Drag attribute clear failed {ex.GetType().Name}");
            }
        }

        if (attributesChanged)
        {
            NotifyDesktop();
        }
    }

    internal static void HideAll(SettingsService settingsService, IEnumerable<WidgetConfig> widgets)
    {
        string[] referenced = CollectPaths(widgets);
        SetHidden(settingsService, referenced, hidden: true);
        RestoreOrphanedRecords(settingsService, referenced);
    }

    internal static void RestoreAll(SettingsService settingsService, IEnumerable<WidgetConfig> widgets)
    {
        string[] referenced = CollectPaths(widgets);
        HashSet<string> all = new(referenced, StringComparer.OrdinalIgnoreCase);
        foreach (string recorded in settingsService
                     .Settings.FileWidget.VirtualGroupOriginalAttributes.Keys.ToArray())
        {
            all.Add(recorded);
        }

        SetHidden(settingsService, all, hidden: false, force: true);
    }

    internal static void HideAllForStartup(SettingsService settingsService) =>
        HideAll(settingsService, settingsService.Settings.Widgets.ToArray());

    internal static void RestoreAllForShutdown(SettingsService settingsService)
    {
        try
        {
            RestoreAll(settingsService, settingsService.Settings.Widgets.ToArray());
        }
        catch (Exception ex)
        {
            App.Log($"[Shutdown] Virtual group restore failed: {ex.Message}");
        }
    }

    /// <summary>
    /// A recorded path that is no longer referenced by any virtual widget
    /// belongs to a session that crashed or a config edited externally:
    /// restore its attributes instead of leaving it hidden forever.
    /// </summary>
    private static void RestoreOrphanedRecords(
        SettingsService settingsService,
        IEnumerable<string> referencedPaths)
    {
        Dictionary<string, int> originals =
            settingsService.Settings.FileWidget.VirtualGroupOriginalAttributes;
        HashSet<string> referenced = referencedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] orphaned = originals.Keys
            .Where(path => !referenced.Contains(path))
            .ToArray();
        if (orphaned.Length == 0)
        {
            return;
        }

        bool attributesChanged = false;
        foreach (string path in orphaned)
        {
            FileAttributes target = (FileAttributes)originals[path];
            originals.Remove(path);
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    continue;
                }

                if (File.GetAttributes(path) != target)
                {
                    File.SetAttributes(path, target);
                    attributesChanged = true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                App.Log($"[VirtualGroup] Orphan attribute restore failed {ex.GetType().Name}");
            }
        }

        settingsService.SaveDebounced();
        if (attributesChanged)
        {
            NotifyDesktop();
        }
    }

    private static HashSet<string> CollectReferencedPaths(SettingsService settingsService) =>
        settingsService.Settings.Widgets
            .Where(widget => widget.IsVirtualGroup)
            .SelectMany(widget => widget.FilePaths)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(NormalizeKey)
            .Where(path => path.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string[] CollectPaths(IEnumerable<WidgetConfig> widgets) =>
        widgets
            .Where(widget => widget.IsVirtualGroup)
            .SelectMany(widget => widget.FilePaths.ToArray())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string NormalizeKey(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Empty;
        }
    }

    private static void NotifyDesktop()
    {
        (string userDesktop, string publicDesktop) = FileService.GetDesktopPaths();
        Win32Helper.NotifyShellDirectoryUpdated(userDesktop);
        Win32Helper.NotifyShellDirectoryUpdated(publicDesktop);
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(
            left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
}
