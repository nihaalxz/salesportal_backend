using System;
using System.IO;
using System.Reflection;
using QuestPDF.Drawing;

namespace TexasPortal.Infrastructure.Pdf;

internal static class PdfFontRegistrar
{
    private static readonly object Sync = new();
    private static bool _registered;

    private static readonly string[] FontFileNames =
    {
        "Roboto-Regular.ttf",
        "Roboto-Bold.ttf",
        "Roboto-Italic.ttf"
    };

    public static void EnsureRegistered()
    {
        if (_registered) return;

        lock (Sync)
        {
            if (_registered) return;

            var fontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
            if (Directory.Exists(fontsDir))
            {
                var ttfFiles = Directory.GetFiles(fontsDir, "*.ttf");
                if (ttfFiles.Length > 0)
                {
                    foreach (var fontFile in ttfFiles)
                    {
                        using var fs = File.OpenRead(fontFile);
                        FontManager.RegisterFont(fs);
                    }
                    _registered = true;
                    return;
                }
            }

            var assembly = Assembly.GetExecutingAssembly();
            foreach (var fileName in FontFileNames)
            {
                var resourceName = $"TexasPortal.Infrastructure.Assets.Fonts.{fileName}";
                using var stream = assembly.GetManifestResourceStream(resourceName);
                if (stream != null)
                {
                    FontManager.RegisterFont(stream);
                }
            }

            _registered = true;
        }
    }
}
