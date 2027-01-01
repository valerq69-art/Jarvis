using System.IO;
using global::Windows.Graphics.Imaging;
using global::Windows.Media.Ocr;

namespace Jarvis.App.Services;

/// <summary>Чтение текста с картинки встроенным распознавателем Windows. Картинка никуда не уходит.</summary>
internal static class ScreenText
{
    public static async Task<string> ReadAsync(byte[] image)
    {
        var engine = OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language("ru"))
            ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("В Windows нет распознавания текста: добавьте русский язык в параметрах Windows.");
        using var memory = new MemoryStream(image);
        using var stream = memory.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var scale = Math.Min(1.0, (double)OcrEngine.MaxImageDimension / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)(decoder.PixelWidth * scale),
            ScaledHeight = (uint)(decoder.PixelHeight * scale),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join("\n", result.Lines.Select(l => l.Text));
    }
}
