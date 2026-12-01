using System;
using System.Runtime.InteropServices;
using Drawing = System.Drawing;

namespace ElegantNoti.Interop;

/// <summary>
/// Extracts an app icon from its AppUserModelId via the Shell ("shell:AppsFolder\{AUMID}").
/// Works for both packaged and classic desktop apps, unlike AppInfo.DisplayInfo.GetLogo.
/// </summary>
internal static class ShellIcon
{
    private const int SIIGBF_BIGGERSIZEOK = 0x1;
    private const int SIIGBF_ICONONLY = 0x4;

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string path, IntPtr pbc, [In] ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hObject, int nCount, ref BITMAP lpObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>Saves the app's icon as PNG. Returns false if it could not be resolved.</summary>
    public static bool TrySavePng(string appUserModelId, string pngPath, int size = 64)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hbmp = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(@"shell:AppsFolder\" + appUserModelId, IntPtr.Zero, ref iid, out factory);
            if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hbmp) != 0
                || hbmp == IntPtr.Zero)
                return false;

            var bm = new BITMAP();
            GetObject(hbmp, Marshal.SizeOf<BITMAP>(), ref bm);
            if (bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return false;

            // The HBITMAP is a 32bpp premultiplied-alpha DIB section; copy it so alpha is kept.
            int height = Math.Abs(bm.bmHeight);
            using var view = new Drawing.Bitmap(bm.bmWidth, height, bm.bmWidthBytes,
                Drawing.Imaging.PixelFormat.Format32bppPArgb, bm.bmBits);
            using var copy = new Drawing.Bitmap(view);
            if (bm.bmHeight > 0) copy.RotateFlip(Drawing.RotateFlipType.RotateNoneFlipY); // bottom-up DIB
            copy.Save(pngPath, Drawing.Imaging.ImageFormat.Png);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }
}
