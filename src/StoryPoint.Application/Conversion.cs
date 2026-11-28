using System.Collections.Immutable;
using StoryPoint.Format;
using StoryPoint.Model;

namespace StoryPoint.Application;

/// <summary>What happened to a feature that a conversion could not keep as it was.</summary>
public enum NoteKind { Lost, Adapted, Ignored }

/// <summary>One line of the report of a conversion. Slides are numbered from 1; none means the whole document.</summary>
public sealed record ConversionNote(NoteKind Kind, string Message, ImmutableArray<int> Slides);

/// <param name="Size">The surface every slide is fitted into, in slide units.</param>
/// <param name="Background">The color left around slides of another shape.</param>
public sealed record PresentationExportOptions(Size Size, string Background);

public sealed record PresentationExport(byte[] Bytes, int Slides, IReadOnlyList<ConversionNote> Notes);

/// <summary>A new native document made from another format, not saved anywhere.</summary>
public sealed record PresentationImport(StoryPackage Package, IReadOnlyList<ConversionNote> Notes);

/// <summary>A file that cannot be converted; the message says why.</summary>
public sealed class ConversionException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Converts to and from another presentation format. Both directions may lose information.</summary>
public interface IPresentationConverter
{
    /// <param name="content">Gives the bytes of a resource.</param>
    PresentationExport Export(Story story, Func<string, ImmutableArray<byte>?> content, PresentationExportOptions options);

    /// <param name="fileName">Names the new document when the file has no title.</param>
    PresentationImport Import(byte[] bytes, string fileName);
}
