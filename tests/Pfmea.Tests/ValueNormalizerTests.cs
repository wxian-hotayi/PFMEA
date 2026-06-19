using FluentAssertions;
using Pfmea.Services.Sync;
using Xunit;

namespace Pfmea.Tests;

public class ValueNormalizerTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("  hello   world  ", "hello world")]
    [InlineData("hello​world", "helloworld")]
    public void Normalize_StripsAndCollapses(string? input, string expected)
    {
        ValueNormalizer.Normalize(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("10", "10.00", true)]
    [InlineData("10", "10.5", false)]
    [InlineData("Smear", "smear", true)]
    [InlineData("Smear", "Smearing", false)]
    [InlineData(null, "", true)]
    [InlineData(" ", "", true)]
    public void AreEquivalent_HandlesNumericAndCase(string? a, string? b, bool expected)
    {
        ValueNormalizer.AreEquivalent(a, b).Should().Be(expected);
    }
}
