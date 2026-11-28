using System.Collections.Immutable;
using StoryPoint.Model;

namespace StoryPoint.Rendering;

/// <summary>An exported file and what could not be reproduced in it.</summary>
public sealed record PdfResult(byte[] Bytes, int Pages, IReadOnlyList<string> Warnings);

/// <summary>Writes the page view of a document as a PDF. Implemented by an adapter chosen by the host.</summary>
public interface IPdfExporter
{
    /// <param name="content">Gives the bytes of a resource.</param>
    /// <exception cref="InvalidOperationException">There is nothing that can be exported.</exception>
    PdfResult Export(Story story, Func<string, ImmutableArray<byte>?> content);
}
