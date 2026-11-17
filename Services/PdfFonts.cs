using QuestPDF.Drawing;
using QuestPDF.Helpers;

namespace HrmsLogin.Services;

/// <summary>
/// Fonts for generated PDFs. QuestPDF's built-in Lato has no Chinese glyphs, so every font file in
/// Resources/fonts (by default Noto Sans SC, SIL Open Font License - see Resources/fonts/OFL.txt) is
/// registered at start-up and used as a fallback after Lato. Latin text therefore looks unchanged and
/// Chinese renders instead of empty boxes. To use another CJK font, drop its .ttf/.otf files into
/// Resources/fonts and change <see cref="Chinese"/> to its family name.
/// </summary>
public static class PdfFonts
{
    public const string Chinese = "Noto Sans SC";

    /// <summary>Font families for <c>DefaultTextStyle(x =&gt; x.FontFamily(PdfFonts.Families))</c>: Lato first, then the CJK fallback.</summary>
    public static readonly string[] Families = [Fonts.Lato, Chinese];

    public static int Registered { get; private set; }

    public static void Register(string contentRootPath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[] { Path.Combine(AppContext.BaseDirectory, "Resources", "fonts"), Path.Combine(contentRootPath, "Resources", "fonts") })
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            {
                if (!seen.Add(Path.GetFileName(file))) continue;
                try
                {
                    using var stream = File.OpenRead(file);
                    FontManager.RegisterFont(stream);
                    Registered++;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"PDF font {Path.GetFileName(file)} could not be registered: {ex.GetType().Name}");
                }
            }
        }
    }
}
