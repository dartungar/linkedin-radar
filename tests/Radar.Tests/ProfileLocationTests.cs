using NUnit.Framework;
using Radar.Core.Discovery;

namespace Radar.Tests;

public sealed class ProfileLocationTests
{
    [Test]
    public void CountryGroupsCombineWithoutDuplicates()
    {
        var africa = ProfileLocations.Expand(["Africa"]);
        var league = ProfileLocations.Expand(["Arab League"]);
        var codes = ProfileLocations.Expand(["IN", "PK", "Africa", "Arab League"]);
        Assert.That(africa, Has.Length.EqualTo(60));
        Assert.That(league, Has.Length.EqualTo(22));
        Assert.That(codes, Is.Unique);
        Assert.That(codes, Is.SupersetOf(new[] { "IN", "PK", "ZA", "EG", "SA", "AE", "MA", "PS", "KE" }));
        Assert.That(codes, Has.None.EqualTo("GE"));
        Assert.That(codes.All(code => ProfileLocations.CountryCode(code) == code), Is.True);
    }

    [TestCase("in", "IN")]
    [TestCase("pK", "PK")]
    [TestCase("africa", "Africa")]
    [TestCase("ARAB LEAGUE", "Arab League")]
    [TestCase("XX", null)]
    [TestCase("IND", null)]
    [TestCase("Remote", null)]
    public void NormalizesOnlySupportedEntries(string input, string? expected) =>
        Assert.That(ProfileLocations.Normalize(input), Is.EqualTo(expected));
}
