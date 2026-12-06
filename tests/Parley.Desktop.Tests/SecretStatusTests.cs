using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Settings;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class SecretStatusTests
{
    [TestMethod]
    public void KeepsOnlyTheLastCharactersOfLongSecrets()
    {
        Assert.AreEqual("wxyz", SecretStatus.Hint("sk-abcdefghwxyz", null));
        Assert.IsNull(SecretStatus.Hint("short", null));
        Assert.AreEqual("1234", SecretStatus.Hint(null, "1234"));
    }

    [TestMethod]
    public void DescribesStoredSecretWithoutRevealingIt()
    {
        var stored = SecretStatus.Describe(stored: true, "wxyz");

        StringAssert.Contains(stored, "(…wxyz)");
        Assert.AreEqual("Not set", SecretStatus.Describe(stored: false, "wxyz"));
    }
}
