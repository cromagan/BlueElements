// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace BlueBasics.Classes;

[SupportedOSPlatform("windows6.1")]
public class WindowsThumbnailProvider {

    #region Fields

    private const string ShellItem2Guid = "7E9FB0D3-919F-4307-AB2E-9B1860310C93";

    #endregion

    #region Enums

    internal enum HResult {
        Ok = 0x0000,
        False = 0x0001,
        InvalidArguments = unchecked((int)0x80070057),
        OutOfMemory = unchecked((int)0x8007000E),
        NoInterface = unchecked((int)0x80004002),
        Fail = unchecked((int)0x80004005),
        ElementNotFound = unchecked((int)0x80070490),
        TypeElementNotFound = unchecked((int)0x8002802B),
        NoObject = unchecked((int)0x800401E5),
        Win32ErrorCanceled = 1223,
        Canceled = unchecked((int)0x800704C7),
        ResourceInUse = unchecked((int)0x800700AA),
        AccessDenied = unchecked((int)0x80030005)
    }

    internal enum Sigdn : uint {
        NORMALDISPLAY = 0,
        PARENTRELATIVEPARSING = 0x80018001,
        PARENTRELATIVEFORADDRESSBAR = 0x8001c001,
        DESKTOPABSOLUTEPARSING = 0x80028000,
        PARENTRELATIVEEDITING = 0x80031001,
        DESKTOPABSOLUTEEDITING = 0x8004c000,
        FILESYSPATH = 0x80058000,
        URL = 0x80068000
    }

    #endregion

    #region Interfaces

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    internal interface IShellItem {

        void BindToHandler(IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid bhid,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            out IntPtr ppv);

        void GetParent(out IShellItem ppsi);

        void GetDisplayName(Sigdn sigdnName, out IntPtr ppszName);

        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);

        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItemImageFactory {

        [PreserveSig]
        HResult GetImage(
            [In][MarshalAs(UnmanagedType.Struct)] NativeSize size,
            [In] ThumbnailOptions flags,
            [Out] out IntPtr phbm);
    }

    #endregion

    #region Methods

    public static Bitmap CreateAlphaBitmap(Bitmap srcBitmap, PixelFormat targetPixelFormat) {
        if (Image.GetPixelFormatSize(srcBitmap.PixelFormat) != 32) { return srcBitmap; }

        var bmpBounds = new Rectangle(0, 0, srcBitmap.Width, srcBitmap.Height);
        var row = new byte[bmpBounds.Width * 4];
        var srcData = srcBitmap.LockBits(bmpBounds, ImageLockMode.ReadOnly, srcBitmap.PixelFormat);
        try {
            var isAlphaBitmap = false;
            for (var y = 0; y < srcData.Height && !isAlphaBitmap; y++) {
                Marshal.Copy(srcData.Scan0 + srcData.Stride * y, row, 0, row.Length);
                for (var x = 3; x < row.Length; x += 4) {
                    if (row[x] is > 0 and < 255) {
                        isAlphaBitmap = true;
                        break;
                    }
                }
            }
            if (!isAlphaBitmap) { return srcBitmap; }

            var result = new Bitmap(bmpBounds.Width, bmpBounds.Height, targetPixelFormat);
            try {
                var dest = result.LockBits(bmpBounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try {
                    for (var y = 0; y < srcData.Height; y++) {
                        Marshal.Copy(srcData.Scan0 + srcData.Stride * y, row, 0, row.Length);
                        Marshal.Copy(row, 0, dest.Scan0 + dest.Stride * y, row.Length);
                    }
                } finally {
                    result.UnlockBits(dest);
                }
                return result;
            } catch {
                result.Dispose();
                throw;
            }
        } finally {
            srcBitmap.UnlockBits(srcData);
        }
    }

    public static Bitmap GetBitmapFromHBitmap(IntPtr nativeHBitmap) {
        var bmp = Image.FromHbitmap(nativeHBitmap);
        try {
            var result = CreateAlphaBitmap(bmp, PixelFormat.Format32bppArgb);
            if (!ReferenceEquals(bmp, result)) { bmp.Dispose(); }
            return result;
        } catch {
            bmp.Dispose();
            throw;
        }
    }

    public static Bitmap? GetThumbnail(string fileName, int width, int height, ThumbnailOptions options) {
        var hBitmap = GetHBitmap(fileName.NormalizeFile(), width, height, options);

        if (hBitmap is null) { return null; }

        try {
            return GetBitmapFromHBitmap((IntPtr)hBitmap);
        } finally {
            DeleteObject((IntPtr)hBitmap);
        }
    }

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeleteObject(IntPtr hObject);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        // The following parameter is not used - binding context.
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem shellItem);

    //[StructLayout(LayoutKind.Sequential)]
    //public struct RGBQUAD
    //{
    //    public byte rgbBlue;
    //    public byte rgbGreen;
    //    public byte rgbRed;
    //    public byte rgbReserved;
    //}
    private static IntPtr? GetHBitmap(string fileName, int width, int height, ThumbnailOptions options) {
        var shellItem2Guid = new Guid(ShellItem2Guid);
        var retCode = SHCreateItemFromParsingName(fileName, IntPtr.Zero, ref shellItem2Guid, out var nativeShellItem);

        if (retCode != 0) { return null; }

        var nativeSize = new NativeSize {
            Width = width,
            Height = height
        };

        try {
            var hr = ((IShellItemImageFactory)nativeShellItem).GetImage(nativeSize, options, out var hBitmap);
            return hr == HResult.Ok ? hBitmap : null;
        } finally {
            Marshal.ReleaseComObject(nativeShellItem);
        }
        //throw Marshal.GetExceptionForHR((int)hr);
    }

    #endregion

    #region Structs

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeSize {
        private int width;
        private int height;

        public int Width { set => width = value; }
        public int Height { set => height = value; }
    }

    #endregion
}