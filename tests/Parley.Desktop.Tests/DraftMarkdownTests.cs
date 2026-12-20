using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class DraftMarkdownTests
{
    [TestMethod]
    public void OnlyTheEditedTokenRevealsItsDelimiters()
    {
        const string source = "**bold** and `code`";
        var ranges = DraftMarkdown.Parse(source);
        Assert.AreEqual(2, ranges.Count);
        Assert.IsTrue(ranges[0].Editing(3));
        Assert.IsFalse(ranges[0].Editing(8));
        Assert.IsFalse(ranges[1].Editing(3));
        Assert.IsTrue(ranges[1].Editing(15));
        Assert.AreEqual("bold", source[ranges[0].ContentStart..ranges[0].ContentEnd]);
    }

    [TestMethod]
    public void LinksAndMultilineCodeKeepTheirSource()
    {
        const string source = "[title](docs/test.md)\n\n```cs\n**literal**\n```";
        var ranges = DraftMarkdown.Parse(source);
        Assert.AreEqual(2, ranges.Count);
        Assert.AreEqual("title", source[ranges[0].ContentStart..ranges[0].ContentEnd]);
        Assert.IsTrue(ranges[1].Code);
    }
}
