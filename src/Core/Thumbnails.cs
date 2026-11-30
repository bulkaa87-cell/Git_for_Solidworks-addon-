// Pictures of files. Windows Explorer gives the picture: for a SOLIDWORKS file it is the
// preview that SOLIDWORKS saves in the file. Old versions go to a temporary file first.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace SolidWorksGit
{
    public sealed class Thumb
    {
        public Bitmap Image;
        /// <summary>True if Windows had no preview and gave the icon of the file type.</summary>
        public bool IsIcon;
    }

    public static class ShellThumbnail
    {
        [ComImport]
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(NativeSize size, int flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeSize
        {
            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP
        {
            public int bmType;
            public int bmWidth;
            public int bmHeight;
            public int bmWidthBytes;
            public ushort bmPlanes;
            public ushort bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct DIBSECTION
        {
            public BITMAP dsBm;
            public BITMAPINFOHEADER dsBmih;
            public uint dsBitfields0;
            public uint dsBitfields1;
            public uint dsBitfields2;
            public IntPtr dshSection;
            public uint dsOffset;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, [In] ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        static extern int GetObject(IntPtr hObject, int size, ref DIBSECTION ds);

        const int SIIGBF_RESIZETOFIT = 0x00;
        const int SIIGBF_ICONONLY = 0x04;
        const int SIIGBF_THUMBNAILONLY = 0x08;

        /// <summary>Gets the picture of a file. Call it on an STA thread. Returns null if Windows gives nothing.</summary>
        public static Thumb Get(string path, int size)
        {
            IShellItemImageFactory factory;
            Guid iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
            try
            {
                var sz = new NativeSize { Width = size, Height = size };
                IntPtr hbm;
                bool icon = false;
                if (factory.GetImage(sz, SIIGBF_RESIZETOFIT | SIIGBF_THUMBNAILONLY, out hbm) != 0 || hbm == IntPtr.Zero)
                {
                    icon = true;
                    if (factory.GetImage(sz, SIIGBF_ICONONLY, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                }
                try
                {
                    return new Thumb { Image = ToBitmap(hbm), IsIcon = icon };
                }
                finally
                {
                    DeleteObject(hbm);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(factory);
            }
        }

        /// <summary>Copies an HBITMAP into a Bitmap and keeps the alpha channel.</summary>
        static Bitmap ToBitmap(IntPtr hbm)
        {
            var ds = new DIBSECTION();
            int size = Marshal.SizeOf(typeof(DIBSECTION));
            if (GetObject(hbm, size, ref ds) != size || ds.dsBm.bmBitsPixel != 32 || ds.dsBm.bmBits == IntPtr.Zero)
                return Image.FromHbitmap(hbm);

            int w = ds.dsBm.bmWidth;
            int h = ds.dsBm.bmHeight;
            int stride = ds.dsBm.bmWidthBytes;
            bool topDown = ds.dsBmih.biHeight < 0;
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int src = topDown ? y : h - 1 - y;
                Marshal.Copy(IntPtr.Add(ds.dsBm.bmBits, src * stride), pixels, y * w * 4, w * 4);
            }
            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0) { hasAlpha = true; break; }
            }
            if (!hasAlpha)
            {
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            }
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(pixels, y * w * 4, IntPtr.Add(data.Scan0, y * data.Stride), w * 4);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return bmp;
        }
    }

    /// <summary>Pictures of blobs, kept as PNG files in %LOCALAPPDATA%\SolidWorksGit\thumbs.</summary>
    public static class ThumbCache
    {
        public static Thumb ForBlob(GitRepo repo, string sha, string fileName, int size)
        {
            string ext = Path.GetExtension(fileName);
            string png = Path.Combine(Paths.Thumbs, sha + "-" + size + ".png");
            string iconPng = Path.Combine(Paths.Thumbs, sha + "-" + size + "-icon.png");
            if (File.Exists(png)) return new Thumb { Image = LoadPng(png), IsIcon = false };
            if (File.Exists(iconPng)) return new Thumb { Image = LoadPng(iconPng), IsIcon = true };

            string tmpDir = Path.Combine(Paths.Thumbs, "tmp");
            Directory.CreateDirectory(tmpDir);
            // One name for each thread: the merge and the compare windows can load the same blob at the same time.
            string tmp = Path.Combine(tmpDir, sha + "-" + System.Threading.Thread.CurrentThread.ManagedThreadId + ext);
            File.WriteAllBytes(tmp, repo.ReadBlob(sha));
            try
            {
                Thumb t = ShellThumbnail.Get(tmp, size);
                if (t == null) return null;
                try { t.Image.Save(t.IsIcon ? iconPng : png, ImageFormat.Png); }
                catch (Exception) { }  // another thread writes the same picture now
                return t;
            }
            finally
            {
                try { File.Delete(tmp); } catch (Exception) { }
            }
        }

        public static Thumb ForFile(string path, int size)
        {
            return File.Exists(path) ? ShellThumbnail.Get(path, size) : null;
        }

        static Bitmap LoadPng(string path)
        {
            // Read through a memory stream. Thus the PNG file stays free.
            using (var ms = new MemoryStream(File.ReadAllBytes(path)))
            using (var img = Image.FromStream(ms))
            {
                return new Bitmap(img);
            }
        }
    }
}
