using StoryPoint.Format;

namespace StoryPoint.Application;

/// <summary>The folder of the StoryPoint documents.</summary>
public sealed class Workspace(string root) : DocumentFolder(root, StoryYaml.FileName, PackageStore.ZipExtension);
