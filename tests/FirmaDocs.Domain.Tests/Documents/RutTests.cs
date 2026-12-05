using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Tests.Documents;

public class RutTests
{
    [Theory]
    [InlineData("12.345.678-5")]
    [InlineData("12345678-5")]
    [InlineData("123456785")]
    [InlineData(" 12345678-5 ")]
    public void Accepts_the_usual_formats_and_normalizes_them(string value)
    {
        Assert.True(Rut.TryParse(value, out var rut));
        Assert.Equal("12345678-5", rut.ToString());
    }

    [Theory]
    [InlineData("10.000.013-K")]
    [InlineData("10000013-k")]
    public void Accepts_K_as_check_digit_in_either_case(string value)
    {
        Assert.True(Rut.TryParse(value, out var rut));
        Assert.Equal("10000013-K", rut.ToString());
    }

    [Fact]
    public void Accepts_zero_as_check_digit() => Assert.True(Rut.TryParse("31-0", out _));

    [Theory]
    [InlineData("12.345.678-4")]
    [InlineData("10000013-0")]
    [InlineData("0-0")]
    [InlineData("123456789-0")]
    [InlineData("12A45678-5")]
    [InlineData("12345678-")]
    [InlineData("-5")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_a_wrong_check_digit_or_a_malformed_value(string? value) =>
        Assert.False(Rut.TryParse(value, out _));

    [Fact]
    public void Two_formats_of_the_same_RUT_are_equal() =>
        Assert.Equal(Rut.Parse("12.345.678-5"), Rut.Parse("123456785"));
}
