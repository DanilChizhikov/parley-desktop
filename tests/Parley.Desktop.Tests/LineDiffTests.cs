using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Presentation;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class LineDiffTests
{
    [TestMethod]
    public void NumbersChangedLinesAndCountsThem()
    {
        var diff = LineDiff.Compare("a\nb\nc", "a\nB\nc\nd");

        Assert.AreEqual(2, diff.Added);
        Assert.AreEqual(1, diff.Removed);
        Assert.AreEqual(DiffLineKind.Hunk, diff.Lines[0].Kind);
        var removed = diff.Lines.Single(line => line.Kind == DiffLineKind.Removed);
        Assert.AreEqual(("b", 2, 0), (removed.Text, removed.OldNumber, removed.NewNumber));
        var inserted = diff.Lines.Where(line => line.Kind == DiffLineKind.Added).Select(line => (line.Text, line.NewNumber)).ToArray();
        CollectionAssert.AreEqual(new[] { ("B", 2), ("d", 4) }, inserted);
    }

    [TestMethod]
    public void ReportsNoLinesForIdenticalText()
    {
        var diff = LineDiff.Compare("same\ntext", "same\ntext");

        Assert.AreEqual(0, diff.Lines.Count);
        Assert.AreEqual(0, diff.Added + diff.Removed);
    }

    [TestMethod]
    public void SplitsDistantChangesIntoSeparateHunks()
    {
        var before = string.Join('\n', Enumerable.Range(1, 30).Select(number => $"line {number}"));
        var after = before.Replace("line 2\n", "line two\n", StringComparison.Ordinal).Replace("line 28", "line twenty-eight", StringComparison.Ordinal);

        var diff = LineDiff.Compare(before, after);

        Assert.AreEqual(2, diff.Lines.Count(line => line.Kind == DiffLineKind.Hunk));
        Assert.IsTrue(diff.Lines.Count < 30);
    }

    [TestMethod]
    public void CapsVeryLongDiffs()
    {
        var after = string.Join('\n', Enumerable.Range(0, DiffDocument.MaxRows + 50).Select(number => number.ToString()));

        var diff = LineDiff.Compare(string.Empty, after);

        Assert.IsTrue(diff.Truncated);
        Assert.AreEqual(DiffDocument.MaxRows, diff.Lines.Count);
        Assert.AreEqual(DiffDocument.MaxRows + 50, diff.Added);
    }

    [TestMethod]
    public void ParsesUnifiedDiffLineNumbers()
    {
        const string patch = "--- a/x\n+++ b/x\n@@ -10,3 +10,3 @@\n keep\n-old\n+new\n tail";

        var diff = UnifiedDiffParser.Parse(patch);

        Assert.AreEqual(1, diff.Added);
        Assert.AreEqual(1, diff.Removed);
        var removed = diff.Lines.Single(line => line.Kind == DiffLineKind.Removed);
        var added = diff.Lines.Single(line => line.Kind == DiffLineKind.Added);
        Assert.AreEqual(11, removed.OldNumber);
        Assert.AreEqual(11, added.NewNumber);
        Assert.IsTrue(UnifiedDiffParser.LooksLikeDiff(patch));
    }

    [TestMethod]
    public void SynthesizesDiffsFromEditArguments()
    {
        const string edit = """{"file_path":"/p/a.cs","old_string":"var x = 1;","new_string":"var x = 2;"}""";
        const string multi = """{"file_path":"/p/a.cs","edits":[{"old_string":"a","new_string":"b"},{"old_string":"c","new_string":"d"}]}""";

        var single = EditDiffSynthesizer.Synthesize("Edit", edit);
        var many = EditDiffSynthesizer.Synthesize("MultiEdit", multi);

        Assert.AreEqual(1, single.Count);
        Assert.AreEqual("/p/a.cs", single[0].Path);
        Assert.AreEqual((1, 1), (single[0].Diff.Added, single[0].Diff.Removed));
        Assert.AreEqual(2, many.Count);
    }
}
