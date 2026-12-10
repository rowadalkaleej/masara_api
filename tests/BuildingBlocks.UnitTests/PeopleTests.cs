using SharedKernel.People;

namespace BuildingBlocks.UnitTests;

/// <summary>Students plan: phone numbers in E.164 (sign-in name, F2) and the national address format (S8).</summary>
public sealed class PeopleTests
{
    [Theory]
    [InlineData("0501234567", "+966501234567")]
    [InlineData("501234567", "+966501234567")]
    [InlineData("966501234567", "+966501234567")]
    [InlineData("00966 50 123 4567", "+966501234567")]
    [InlineData("+966-50-123-4567", "+966501234567")]
    [InlineData("+201001234567", "+201001234567")]
    public void Phones_AreNormalizedToE164(string input, string expected) => Assert.Equal(expected, PhoneNumbers.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12")]
    [InlineData("9665012345")]
    public void WrongPhones_AreNull(string? input) => Assert.Null(PhoneNumbers.Normalize(input));

    [Fact]
    public void TheAddressChecksEachPart()
    {
        Assert.Null(new NationalAddress("1234", "Street", "District", "City", "12345", "5678", "abcd1234").FirstInvalidPart());
        Assert.Null(NationalAddress.Empty.FirstInvalidPart());
        Assert.NotNull(new NationalAddress(BuildingNumber: "12").FirstInvalidPart());
        Assert.NotNull(new NationalAddress(PostalCode: "1234a").FirstInvalidPart());
        Assert.Equal("ABCD1234", new NationalAddress(ShortCode: " abcd1234 ").Clean().ShortCode);
    }
}
