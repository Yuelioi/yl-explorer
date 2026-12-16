namespace YueliExplorer;

internal static class ShellFolder
{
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
