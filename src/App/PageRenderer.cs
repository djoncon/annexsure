using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace AnnexureTools.App;

/// <summary>
/// Turns a PDF page into a JPEG picture using the PDF renderer built into Windows 10 and 11, and makes smaller
/// copies of large pictures. Local only: nothing here uses the network.
/// </summary>
public sealed class PageRenderer : IDisposable
{
    readonly Dictionary<string, PdfDocument> _docs = new(StringComparer.OrdinalIgnoreCase);

    public static PageRenderer? TryCreate()
    {
        try
        {
            // Touch a WinRT type so that a machine without the renderer fails here, once, rather than mid-build.
            _ = BitmapEncoder.JpegEncoderId;
            return new PageRenderer();
        }
        catch (Exception) { return null; }
    }

    /// <param name="widthPoints">Width the page will be drawn at, in points; with dpi this sets the pixel size.</param>
    /// <param name="quality">JPEG quality, 1 to 100.</param>
    public byte[] Render(string path, int pageIndex, double widthPoints, double heightPoints, int dpi, int quality)
    {
        try { return RenderAsync(Path.GetFullPath(path), pageIndex, widthPoints, heightPoints, dpi, quality).GetAwaiter().GetResult(); }
        catch (ToolException) { throw; }
        catch (Exception e) { throw new ToolException($"page {pageIndex + 1} of {Path.GetFileName(path)} could not be turned into a picture ({e.Message})"); }
    }

    /// <summary>
    /// A smaller JPEG copy of a picture file, the right way up, for drawing at the given size and resolution.
    /// Returns null if the picture is already no bigger than that, so the original should be used.
    /// </summary>
    public byte[]? ShrinkPicture(string path, double widthPoints, int dpi, int quality)
    {
        try { return ShrinkAsync(path, widthPoints, dpi, quality).GetAwaiter().GetResult(); }
        catch (Exception e) { throw new ToolException($"the picture {Path.GetFileName(path)} could not be made smaller ({e.Message})"); }
    }

    async Task<byte[]> RenderAsync(string path, int pageIndex, double widthPoints, double heightPoints, int dpi, int quality)
    {
        if (!_docs.TryGetValue(path, out var doc))
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(path);
            doc = await PdfDocument.LoadFromFileAsync(file);
            _docs[path] = doc;
        }
        using PdfPage page = doc.GetPage((uint)pageIndex);
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(widthPoints / 72.0 * dpi)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(heightPoints / 72.0 * dpi)),
            BitmapEncoderId = BitmapEncoder.BmpEncoderId,       // exact pixels; the JPEG is made below, at the quality asked for
        };
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, options);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return await EncodeJpegAsync(data.DetachPixelData(), decoder.PixelWidth, decoder.PixelHeight, quality);
    }

    async Task<byte[]?> ShrinkAsync(string path, double widthPoints, int dpi, int quality)
    {
        byte[] source = File.ReadAllBytes(path);
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(source);
            await writer.StoreAsync();
            await writer.FlushAsync();
        }
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        uint wanted = (uint)Math.Max(1, Math.Round(widthPoints / 72.0 * dpi));
        if (decoder.OrientedPixelWidth <= wanted * 1.1) return null;
        double f = (double)wanted / decoder.OrientedPixelWidth;
        bool turned = decoder.OrientedPixelWidth != decoder.PixelWidth;        // the camera's note says the picture is on its side
        uint sw = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * f)), sh = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * f));
        var transform = new BitmapTransform { ScaledWidth = sw, ScaledHeight = sh, InterpolationMode = BitmapInterpolationMode.Fant };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] pixels = data.DetachPixelData();
        uint w = turned ? sh : sw, h = turned ? sw : sh;
        if (pixels.Length != (long)w * h * 4) return null;                      // not what was expected: use the original instead
        return await EncodeJpegAsync(pixels, w, h, quality);
    }

    /// <summary>Makes a JPEG from BGRA pixels. See-through areas become white. The result carries no camera notes.</summary>
    public static async Task<byte[]> EncodeJpegAsync(byte[] bgra, uint width, uint height, int quality)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            if (a == 255) continue;
            bgra[i] = (byte)((bgra[i] * a + 255 * (255 - a)) / 255);
            bgra[i + 1] = (byte)((bgra[i + 1] * a + 255 * (255 - a)) / 255);
            bgra[i + 2] = (byte)((bgra[i + 2] * a + 255 * (255 - a)) / 255);
            bgra[i + 3] = 255;
        }
        using var stream = new InMemoryRandomAccessStream();
        var props = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(Math.Clamp(quality, 1, 100) / 100f, PropertyType.Single) } };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, props);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, 96, 96, bgra);
        await encoder.FlushAsync();
        uint size = (uint)stream.Size;
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync(size);
        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        return bytes;
    }

    public void Dispose() => _docs.Clear();
}
