using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace YLExplorer;

internal static partial class FluentIcons
{
    // GDI (WinForms / TextRenderer) and GDI+ (FontFamily) have separate private
    // font tables. Both registrations live only in this process.
    private static readonly PrivateFontCollection Fonts = new();
    private static readonly FontFamily Family;

    static FluentIcons()
    {
        using var stream = typeof(FluentIcons).Assembly.GetManifestResourceStream("FluentIcons.ttf")!;
        var data = new byte[checked((int)stream.Length)];
        stream.ReadExactly(data);
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        var address = pin.AddrOfPinnedObject();
        var handle = AddFontMemResourceEx(address, (uint)data.Length, 0, out _);
        if (handle == 0) throw new InvalidOperationException("无法加载应用图标。");
        Fonts.AddMemoryFont(address, data.Length);
        Family = Fonts.Families.Single();
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Family.Dispose();
            Fonts.Dispose();
            RemoveFontMemResourceEx(handle);
            pin.Free();
        };
    }

    internal static Font Create(float size) => new(Family, size, GraphicsUnit.Point);
    internal static Font Pixels(float size) => new(Family, size, GraphicsUnit.Pixel);

    [DllImport("gdi32.dll")]
    private static extern nint AddFontMemResourceEx(nint data, uint size, nint reserved, out uint count);
    [DllImport("gdi32.dll")]
    private static extern bool RemoveFontMemResourceEx(nint handle);
}
