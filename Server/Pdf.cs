using PDFtoImage;
using SkiaSharp;

class PdfRefused(string message) : Exception(message);

/// <summary>Transforme chaque page en image, pour un affichage identique sur tous les écrans.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows"), System.Runtime.Versioning.SupportedOSPlatform("linux")]
static class Pdf
{
    const int LongSide = 2560, MaxPages = 200;
    static readonly Lock Gate = new(); // PDFium ne traite qu'un document à la fois

    public static string[] ToImages(string pdf, string folder, string id, Action<int> progress)
    {
        lock (Gate)
        {
            try
            {
                using var stream = File.OpenRead(pdf);
                var sizes = Conversion.GetPageSizes(stream, leaveOpen: true);
                if (sizes.Count == 0) throw new PdfRefused("Ce PDF ne contient aucune page.");
                if (sizes.Count > MaxPages) throw new PdfRefused($"Ce document compte {sizes.Count} pages. Le maximum est {MaxPages}.");
                var files = new string[sizes.Count];
                for (var i = 0; i < files.Length; i++)
                {
                    var wide = sizes[i].Width >= sizes[i].Height;
                    stream.Position = 0;
                    using var page = Conversion.ToImage(stream, i, leaveOpen: true, options: new RenderOptions(
                        Width: wide ? LongSide : null, Height: wide ? null : LongSide, WithAnnotations: true, WithFormFill: true, WithAspectRatio: true, BackgroundColor: SKColors.White));
                    files[i] = $"{id}-{i + 1}.jpg";
                    progress(i * 100 / files.Length);
                    using var f = File.Create(Path.Combine(folder, files[i]));
                    page.Encode(f, SKEncodedImageFormat.Jpeg, 92);
                }
                return files;
            }
            catch (Exception e) when (e is not (PdfRefused or IOException or OutOfMemoryException or OperationCanceledException))
            {
                throw new PdfRefused("Ce PDF est illisible ou protégé par un mot de passe.");
            }
        }
    }
}
