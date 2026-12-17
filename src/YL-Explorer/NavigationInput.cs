namespace YLExplorer;

// A borderless single-line edit normally forces its own height. An edit that was hidden
// during a monitor change can still report the previous monitor's metrics when first shown.
internal sealed class NavigationInput : TextBox
{
    internal NavigationInput()
    {
        BorderStyle = BorderStyle.None;
        AutoSize = false;
    }

    internal int LineHeight => Math.Max(PreferredHeight, (Parent?.Font ?? Font).Height);

    internal void Place(int left, int right, int rowHeight)
    {
        int line = LineHeight;
        SetBounds(left, (rowHeight - line) / 2, Math.Max(1, right - left), line);
    }
}
