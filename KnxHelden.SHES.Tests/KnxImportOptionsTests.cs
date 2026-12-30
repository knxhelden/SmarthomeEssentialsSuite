using KnxHelden.SHES.Services.Knx;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class KnxImportOptionsTests
{
    [TestMethod]
    [DataRow("", false)]
    [DataRow("   ", false)]
    [DataRow(" AB ", false)]
    [DataRow("001", true)]
    [DataRow("123456789012", true)]
    [DataRow("1234567890123", false)]
    public void ValidatesTrimmedProjectNumber(string number, bool expected)
    {
        Assert.AreEqual(expected, KnxImportOptions.IsValidNumber(number));
    }
}
