using System.Collections.Immutable;
using StoryPoint.Application;
using StoryPoint.Model;
using StoryPoint.Rendering;

namespace StoryPoint.Interop.Pptx;

/// <summary>Converts to and from .pptx without PowerPoint.</summary>
/// <param name="highlighter">Colors code blocks on export.</param>
public sealed class PptxConverter(ICodeHighlighter highlighter) : IPresentationConverter
{
    public PresentationExport Export(Story story, Func<string, ImmutableArray<byte>?> content, PresentationExportOptions options) =>
        new PptxExporter(story, content, options, highlighter).Run();

    public PresentationImport Import(byte[] bytes, string fileName) => PptxImporter.Run(bytes, fileName);
}
