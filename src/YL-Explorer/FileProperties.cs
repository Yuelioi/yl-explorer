using System.Runtime.InteropServices;

namespace YLExplorer;

internal static class FileProperties
{
    internal readonly record struct Field(string Section, string Label, string Value);

    // Use the same formatted values and units that Windows displays in Properties.
    private static readonly (string Section, string Label, string Key)[] Fields =
    [
        ("图像", "尺寸", "Image.Dimensions"),
        ("图像", "水平分辨率", "Image.HorizontalResolution"),
        ("图像", "垂直分辨率", "Image.VerticalResolution"),
        ("图像", "位深度", "Image.BitDepth"),
        ("图像", "颜色空间", "Image.ColorSpace"),
        ("拍摄信息", "拍摄时间", "Photo.DateTaken"),
        ("拍摄信息", "相机品牌", "Photo.CameraManufacturer"),
        ("拍摄信息", "相机型号", "Photo.CameraModel"),
        ("拍摄信息", "镜头型号", "Photo.LensModel"),
        ("拍摄信息", "焦距", "Photo.FocalLength"),
        ("拍摄信息", "光圈", "Photo.FNumber"),
        ("拍摄信息", "曝光时间", "Photo.ExposureTime"),
        ("拍摄信息", "感光度", "Photo.ISOSpeed"),
        ("媒体", "时长", "Media.Duration"),
        ("媒体", "帧宽度", "Video.FrameWidth"),
        ("媒体", "帧高度", "Video.FrameHeight"),
        ("媒体", "帧速率", "Video.FrameRate"),
        ("媒体", "总比特率", "Video.TotalBitrate"),
        ("音频", "艺术家", "Music.Artist"),
        ("音频", "专辑", "Music.AlbumTitle"),
        ("音频", "比特率", "Audio.EncodingBitrate"),
        ("音频", "采样率", "Audio.SampleRate"),
        ("音频", "声道", "Audio.ChannelCount"),
        ("文档", "页数", "Document.PageCount"),
        ("文档", "字数", "Document.WordCount"),
        ("说明", "标题", "Title"),
        ("说明", "作者", "Author"),
        ("说明", "标记", "Keywords"),
        ("说明", "备注", "Comment"),
        ("说明", "版权", "Copyright"),
        ("说明", "程序名称", "ApplicationName"),
        ("版本", "产品名称", "Software.ProductName"),
        ("版本", "文件版本", "FileVersion"),
        ("版本", "公司", "Company")
    ];

    internal static void Read(string path, List<Field> fields, CancellationToken token)
    {
        if (SHGetPropertyStoreFromParsingName(path, 0, 0, typeof(IPropertyStore).GUID, out var store) < 0) return;
        try
        {
            foreach (var (section, label, name) in Fields)
            {
                token.ThrowIfCancellationRequested();
                if (PSGetPropertyKeyFromName("System." + name, out var key) < 0) continue;
                if (store.GetValue(key, out var value) < 0) continue;
                try
                {
                    const ushort vtFileTime = 64;
                    if (value.Type == vtFileTime && value.FileTime > 0 && value.FileTime <= DateTime.MaxValue.ToFileTimeUtc())
                    {
                        // The user's short date format may omit the year of a photo.
                        fields.Add(new(section, label, DateTime.FromFileTime(value.FileTime).ToString("yyyy-MM-dd HH:mm:ss")));
                        continue;
                    }
                    if (value.Type <= 1 || PSFormatForDisplayAlloc(key, value, 0, out var text) < 0 ||
                        string.IsNullOrWhiteSpace(text)) continue;
                    fields.Add(new(section, label, text.Trim()));
                }
                finally { PropVariantClear(ref value); }
            }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    // x64 PROPVARIANT has an 8-byte header followed by a 16-byte union.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(8)] internal long FileTime;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, nint context, uint flags,
        in Guid iid, out IPropertyStore store);
    [DllImport("propsys.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int PSGetPropertyKeyFromName(string name, out PropertyKey key);
    [DllImport("propsys.dll", ExactSpelling = true)]
    private static extern int PSFormatForDisplayAlloc(in PropertyKey key, in PropVariant value, uint flags,
        [MarshalAs(UnmanagedType.LPWStr)] out string text);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PropVariant value);
}
