namespace YLExplorer;

internal static class ShellFolder
{
    internal const string SelectPrefix = "/select,";

    // Windows has already removed command-line quotes. Only the first comma
    // belongs to the switch. The remaining commas are part of the item name.
    internal static bool TryParseSelect(string[] args, out string target)
    {
        target = "";
        if (args.Length == 0 || !args[0].StartsWith(SelectPrefix, StringComparison.OrdinalIgnoreCase)) return false;
        string suffix = args[0][SelectPrefix.Length..].TrimStart();
        string? item = args.Length switch
        {
            1 => suffix,
            2 when suffix.Length == 0 => args[1],
            _ => null
        };
        if (string.IsNullOrWhiteSpace(item) || item.IndexOfAny(['"', '*', '?']) >= 0) return false;
        try
        {
            // Resolve relative paths in the caller's working directory, before forwarding.
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(item));
            if (!Workspace.ValidLocation(path) || Path.GetDirectoryName(path) == null) return false;
            target = path;
            return true;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static bool TryNormalize(string input, out string folder)
    {
        folder = "";
        if (!Path.IsPathFullyQualified(input)) return false;
        try
        {
            // The registry verb appends "\." so even "E:\" is quoted safely.
            folder = Path.GetFullPath(input);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
