// Validates the sample document against the draft schema, runs negative controls and checks resource hashes.
// Usage (from the repository root): dotnet run --file ops/ValidateFormatSample.cs -- docs/format/story-v1.draft.xsd docs/format/sample
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

var (xsd, folder) = (args[0], args[1]);
var text = File.ReadAllText(Path.Combine(folder, "story.xml"));
var failures = 0;

var messages = Validate(text);
Console.WriteLine($"sample: {messages.Count} validation message(s)");
messages.ForEach(Console.WriteLine);
failures += messages.Count;

(string Name, string From, string To)[] controls =
[
    ("dangling reference", "target=\"obj-code\"", "target=\"obj-missing\""),
    ("duplicate id", "id=\"obj-arrow\"", "id=\"obj-code\""),
    ("opacity above 1", "opacity=\"0.9\"", "opacity=\"1.9\""),
    ("absolute path", "path=\"resources/images/pixel.png\"", "path=\"/etc/pixel.png\""),
    ("unknown element", "<Presentation ", "<Surprise/><Presentation "),
];
foreach (var (name, from, to) in controls)
{
    if (!text.Contains(from)) { Console.WriteLine($"{name}: control text not found"); failures++; continue; }
    var found = Validate(text.Replace(from, to));
    Console.WriteLine($"{name}: {(found.Count > 0 ? "rejected - " + found[0] : "ACCEPTED (unexpected)")}");
    if (found.Count == 0) failures++;
}

XNamespace ns = "urn:storypoint:document";
foreach (var resource in XDocument.Parse(text).Descendants(ns + "Resource"))
{
    var path = (string)resource.Attribute("path")!;
    var actual = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, path))));
    var ok = actual == (string)resource.Attribute("sha256")!;
    Console.WriteLine($"{path}: {(ok ? "hash matches" : "hash DIFFERS, actual " + actual)}");
    if (!ok) failures++;
}
Console.WriteLine($"failures: {failures}");
return failures == 0 ? 0 : 1;

List<string> Validate(string xml)
{
    var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, ValidationType = ValidationType.Schema };
    settings.Schemas.Add("urn:storypoint:document", xsd);
    settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
    var found = new List<string>();
    settings.ValidationEventHandler += (_, e) => found.Add($"{e.Severity} line {e.Exception.LineNumber}: {e.Message}");
    using var reader = XmlReader.Create(new StringReader(xml), settings);
    while (reader.Read()) { }
    return found;
}
