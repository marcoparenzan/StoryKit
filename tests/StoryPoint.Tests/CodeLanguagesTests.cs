using StoryPoint.UI;

namespace StoryPoint.Tests;

public class CodeLanguagesTests
{
    [Theory]
    [InlineData("csharp", "csharp")]
    [InlineData(" C# ", "csharp")]
    [InlineData("pysharp", "python")]
    [InlineData("YML", "yaml")]
    [InlineData("yaml", "yaml")]
    [InlineData("ps1", "powershell")]
    [InlineData("cobol", "plaintext")]
    [InlineData("", "plaintext")]
    public void Names_of_documents_become_languages_of_the_editor(string name, string expected) =>
        Assert.Equal(expected, CodeLanguages.Of(name));

    [Fact]
    public void Every_offered_language_is_known() =>
        Assert.All(CodeLanguages.Offered, name => Assert.Equal(name, CodeLanguages.Of(name)));
}
