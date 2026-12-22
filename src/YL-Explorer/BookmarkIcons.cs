using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace YLExplorer;

// Store only the 32x32 BGRA pixels. A backup never supplies an image path or a decoder payload.
internal static class GroupPicture
{
    internal const int Side = 32, Bytes = Side * Side * 4;

    internal static byte[] FromFile(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 4 * 1024 * 1024) throw new InvalidDataException("图标文件不能超过 4 MB。");
        if (Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase))
        {
            using var icon = new Icon(file, Side, Side);
            using var image = icon.ToBitmap();
            return Encode(image);
        }
        using var png = Image.FromStream(file);
        if (png.RawFormat.Guid != ImageFormat.Png.Guid || png.Width > 4096 || png.Height > 4096)
            throw new InvalidDataException("请选择不超过 4096 × 4096 像素的 PNG 图片。");
        return Encode(png);
    }

    internal static byte[] Encode(Image source)
    {
        using var image = new Bitmap(Side, Side);
        using (var g = Graphics.FromImage(image))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            float scale = (float)Side / Math.Max(source.Width, source.Height);
            float w = scale * source.Width, h = scale * source.Height;
            g.DrawImage(source, (Side - w) / 2, (Side - h) / 2, w, h);
        }
        var pixels = new byte[Bytes];
        var data = image.LockBits(new(0, 0, Side, Side), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(data.Scan0, pixels, 0, Bytes); }
        finally { image.UnlockBits(data); }
        return pixels;
    }

    internal static Bitmap Decode(byte[] pixels)
    {
        if (pixels.Length != Bytes) throw new InvalidDataException("分组图标数据不完整。");
        var image = new Bitmap(Side, Side);
        var data = image.LockBits(new(0, 0, Side, Side), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try { Marshal.Copy(pixels, 0, data.Scan0, Bytes); }
        finally { image.UnlockBits(data); }
        return image;
    }
}

internal sealed partial class BookmarkBar
{
    private readonly FolderIcons folders = new();
    private readonly Dictionary<byte[], Bitmap> pictures = [];

    internal void RefreshIcon(string path) => folders.Refresh(path);

    private Bitmap ImageFor(Favorite entry)
    {
        if (!entry.IsGroup) return folders.Get(entry.Path) ?? folder;
        if (entry.Picture is not { Length: GroupPicture.Bytes } pixels) return groupIcon;
        if (!pictures.TryGetValue(pixels, out var bitmap))
            pictures.Add(pixels, bitmap = GroupPicture.Decode(pixels));
        return bitmap;
    }

    private void BindIcon(ToolStripItem item, Favorite entry)
    {
        item.Image = ImageFor(entry);
        if (entry.IsGroup) return;
        void Update(string path)
        {
            if (!item.IsDisposed && path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase))
                item.Image = ImageFor(entry);
        }
        folders.Changed += Update;
        item.Disposed += (_, _) => folders.Changed -= Update;
    }

    private void TrimIcons()
    {
        var nodes = Root.Walk().ToArray();
        folders.Retain(nodes.Select(n => n.Path));
        var keep = nodes.Select(n => n.Picture).ToHashSet();
        foreach (var (pixels, image) in pictures)
            if (!keep.Contains(pixels))
            {
                pictures.Remove(pixels);
                image.Dispose();
            }
    }

    // Replace one image in place when the Shell responds. Don't rebuild the tree,
    // change selection, or reset the user's scroll position to refresh an icon.
    internal sealed class IconList : IDisposable
    {
        private readonly BookmarkBar bar;
        private readonly Control view;
        private readonly Dictionary<Favorite, int> indices = [];
        private readonly Dictionary<string, Favorite> byPath = new(StringComparer.OrdinalIgnoreCase);
        internal ImageList Images { get; } = new() { ColorDepth = ColorDepth.Depth32Bit };

        internal IconList(BookmarkBar bar, Control view)
        {
            this.bar = bar;
            this.view = view;
            bar.folders.Changed += Update;
        }

        internal void Reset(Size size)
        {
            indices.Clear();
            byPath.Clear();
            Images.Images.Clear();
            if (Images.ImageSize != size) Images.ImageSize = size;
            _ = Images.Handle;
        }

        internal int Index(Favorite entry)
        {
            if (indices.TryGetValue(entry, out int index)) return index;
            using var image = Frame(bar.ImageFor(entry));
            index = Images.Images.Count;
            Images.Images.Add(image);
            indices.Add(entry, index);
            if (!entry.IsGroup) byPath[entry.Path] = entry;
            return index;
        }

        private Bitmap Frame(Image image)
        {
            int side = Images.ImageSize.Width;
            var frame = new Bitmap(side, Images.ImageSize.Height);
            using var g = Graphics.FromImage(frame);
            g.DrawImage(image, 0, (frame.Height - side) / 2, side, side);
            return frame;
        }

        private void Update(string path)
        {
            if (!byPath.TryGetValue(path, out var entry)) return;
            using var image = Frame(bar.ImageFor(entry));
            Images.Images[indices[entry]] = image;
            view.Invalidate();
        }

        public void Dispose()
        {
            bar.folders.Changed -= Update;
            Images.Dispose();
        }
    }
}
