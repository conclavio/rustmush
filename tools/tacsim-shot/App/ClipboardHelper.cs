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
            // Clipboard DataObject keeps a reference to the PNG MemoryStream while held by the clipboard,
            // and Clipboard.SetDataObject(..., copy: true) copies the data onto the Windows clipboard.
            using var pngStream = new MemoryStream(png, writable: false);
            var data = new DataObject();
            data.SetData(DataFormats.Bitmap, true, bitmap);
            data.SetData("PNG", false, pngStream);

            return RetryClipboard(() => Clipboard.SetDataObject(data, copy: true), out error);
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

        var files = new StringCollection { Path.GetFullPath(filePath) };
        return RetryClipboard(() => Clipboard.SetFileDropList(files), out error);
    }

    private static byte[] EncodePng(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static bool RetryClipboard(Action action, out string? error)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                action();
                error = null;
                return true;
            }
            catch (ExternalException ex)
            {
                last = ex;
                Thread.Sleep(25 * (attempt + 1));
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
        error = last?.Message ?? "Windows clipboard is busy.";
        return false;
    }
}
