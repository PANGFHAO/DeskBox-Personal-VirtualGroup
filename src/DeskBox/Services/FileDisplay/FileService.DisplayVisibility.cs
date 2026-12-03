namespace DeskBox.Services;

public sealed partial class FileService
{
    public static bool ShouldDisplayEntry(string path, bool includeHidden = false)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                return false;
            }

            var name = Path.GetFileName(path);
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (includeHidden)
            {
                // Hidden-entry bypass is used by virtual group references:
                // their desktop files are hidden while the box references them.
                return true;
            }

            var attr = File.GetAttributes(path);
            return (attr & System.IO.FileAttributes.Hidden) == 0;
        }
        catch
        {
            return false;
        }
    }
}
