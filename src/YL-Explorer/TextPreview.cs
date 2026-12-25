using System.Text;
using System.Text.RegularExpressions;

namespace YLExplorer;

internal sealed partial class TextPreview : UserControl
{
    private readonly RichTextBox editor = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, WordWrap = false, DetectUrls = false,
        BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Color.FromArgb(32, 46, 64),
        Font = new Font("Consolas", 10.5F), AccessibleName = "文件内容"
    };

    internal void ApplyTheme()
    {
        BackColor = AppTheme.Surface;
        editor.BackColor = AppTheme.Paper;
        editor.ForeColor = AppTheme.Ink;
    }

    public TextPreview()
    {
        BackColor = Color.FromArgb(247, 249, 252);
        Padding = new Padding(44, 6, 0, 0);
        Controls.Add(editor);
        editor.VScroll += (_, _) => Invalidate();
        editor.ContentsResized += (_, _) => Invalidate();
        DoubleBuffered = true;
    }

    internal string Content => editor.Text;

    internal void ClearText()
    {
        if (editor.IsHandleCreated && editor.TextLength != 0) editor.Clear();
    }

    internal void Display(string rtf)
    {
        editor.Rtf = rtf;
        editor.Select(0, 0);
        editor.ScrollToCaret();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (editor.TextLength == 0) return;
        int first = editor.GetLineFromCharIndex(editor.GetCharIndexFromPosition(Point.Empty));
        using var numbers = new Font(editor.Font.FontFamily, editor.Font.Size * editor.ZoomFactor);
        int index = editor.GetFirstCharIndexFromLine(first);
        if (index < 0) return;
        int y = editor.Top + editor.GetPositionFromCharIndex(index).Y;
        for (int i = first; index >= 0 && y < Height && i < first + Height; i++)
        {
            // Mixed CJK and Latin fonts can give each RichEdit line a different height.
            index = editor.GetFirstCharIndexFromLine(i + 1);
            int next = index < 0 ? y + numbers.Height + LogicalToDeviceUnits(5) :
                editor.Top + editor.GetPositionFromCharIndex(index).Y;
            TextRenderer.DrawText(e.Graphics, (i + 1).ToString(), numbers,
                new Rectangle(0, y, Padding.Left - LogicalToDeviceUnits(8), Math.Max(1, next - y)),
                AppTheme.Muted, TextFormatFlags.Right | TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            y = next;
        }
    }

    [GeneratedRegex("""//[^\r\n]*|/\*[\s\S]*?\*/|"(?:[^"\\\r\n]|\\.)*"|'(?:[^'\\\r\n]|\\.)*'|\b(?:using|namespace|public|internal|protected|private|class|record|enum|struct|static|void|new|this|default|const|sealed|readonly|partial|async|await|var|int|string|char|bool|double|long|float|out|ref|in|is|as|if|else|foreach|for|while|switch|case|break|continue|yield|return|true|false|null|try|catch|finally|when|throw|function|import|export|from|let|def|pass|None|True|False|interface|type|extends|fn|use|pub|impl|match|mut|package|func|go|[0-9]+)\b""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Tokens();

    internal static void AppendEscaped(StringBuilder rtf, ReadOnlySpan<char> span)
    {
        foreach (char c in span)
        {
            switch (c)
            {
                case '\n': rtf.Append(@"\par "); break;
                case '\r': break;
                case '\t': rtf.Append(@"\tab "); break;
                case '\\': case '{': case '}': rtf.Append('\\').Append(c); break;
                case > '~': rtf.Append(@"\u").Append(unchecked((short)c)).Append('?'); break;
                case >= ' ': rtf.Append(c); break;
            }
        }
    }

    internal static string Format(string text, bool highlight, CancellationToken token)
    {
        var rtf = new StringBuilder(AppTheme.Dark
            ? @"{\rtf1\ansi\deff0{\fonttbl{\f0 Consolas;}}{\colortbl ;\red230\green234\blue240;\red120\green190\blue255;\red134\green210\blue159;\red247\green164\blue139;}\f0\fs21\cf1 "
            : @"{\rtf1\ansi\deff0{\fonttbl{\f0 Consolas;}}{\colortbl ;\red32\green46\blue64;\red16\green83\blue187;\red27\green128\blue76;\red167\green57\blue43;}\f0\fs21\cf1 ");
        int cursor = 0;
        if (highlight)
        {
            foreach (var match in Tokens().EnumerateMatches(text))
            {
                token.ThrowIfCancellationRequested();
                AppendEscaped(rtf, text.AsSpan(cursor, match.Index - cursor));
                rtf.Append(text[match.Index] switch { '/' => @"\cf3 ", '"' or '\'' => @"\cf4 ", _ => @"\cf2 " });
                AppendEscaped(rtf, text.AsSpan(match.Index, match.Length));
                rtf.Append(@"\cf1 ");
                cursor = match.Index + match.Length;
            }
        }
        AppendEscaped(rtf, text.AsSpan(cursor));
        return rtf.Append('}').ToString();
    }
}
