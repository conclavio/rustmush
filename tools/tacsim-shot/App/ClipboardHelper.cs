using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TacSimShot.App;

/// <summary>
/// Reliable STA clipboard helpers for copying PNG screenshots (both Bitmap and lossless PNG stream)
/// and video file drops with short retry handling for transient Windows clipboard contention.
/// </summary>
public static class ClipboardHelper
{
    public static bool TryCopyImageFile(string pngPath, out string? error)
    {
        error = null;
        if (!File.Exists(pngPath))
        {
            error = $"File not found: {pngPath}";
            return false;
        }

        try
        {
            byte[] pngBytes = File.ReadAllBytes(pngPath);
            using var imgMs = new MemoryStream(pngBytes);
            using var temp = Image.FromStream(imgMs);
            using var bmp = new Bitmap(temp);
            return TryCopyBitmapAndPng(bmp, pngBytes, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryCopyBitmapAndPng(Bitmap bitmap, byte[]? pngBytes, out string? error)
    {
        error = null;
        try
        {
            byte[] png = pngBytes ?? EncodePng(bitmap);
            // Clipboard.SetDataObject(..., copy: true, retryTimes, retryDelay) renders both formats
            // onto Windows clipboard memory with bounded retries (~250-500ms max instead of nested loops).
            using var pngStream = new MemoryStream(png, writable: false);
            var data = new DataObject();
            data.SetData(DataFormats.Bitmap, true, bitmap);
            data.SetData("PNG", false, pngStream);

            try
            {
                Clipboard.SetDataObject(data, copy: true, retryTimes: 5, retryDelay: 50);
                return true;
            }
            catch (ExternalException ex)
            {
                // If OleSetClipboard succeeded but OleFlushClipboard failed, clear the live
                // OLE DataObject before pngStream/bitmap are disposed.
                try { Clipboard.Clear(); } catch { }
                error = ex.Message;
                return false;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryCopyFileDrop(string filePath, out string? error)
    {
        error = null;
        if (!File.Exists(filePath))
        {
            error = $"File not found: {filePath}";
            return false;
        }

        try
        {
            var files = new StringCollection { Path.GetFullPath(filePath) };
            var data = new DataObject();
            data.SetFileDropList(files);
            Clipboard.SetDataObject(data, copy: true, retryTimes: 5, retryDelay: 50);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static byte[] EncodePng(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}
