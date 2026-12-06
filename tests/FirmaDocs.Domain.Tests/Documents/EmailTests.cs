using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Tests.Documents;

public class EmailTests
{
    [Theory]
    [InlineData("ana@example.com")]
    [InlineData("ana.perez+contratos@empresa.cl")]
    public void Accepts_an_address_with_a_local_part_and_a_domain(string value) =>
        Assert.True(Email.TryParse(value, out _));

    [Theory]
    [InlineData("ana")]
    [InlineData("@example.com")]
    [InlineData("ana@")]
    [InlineData("ana@example")]
    [InlineData("ana@@example.com")]
    [InlineData("ana perez@example.com")]
    [InlineData("ana@.example.com")]
    [InlineData("ana\0@example.com")]
    [InlineData("ana@example.com\u0007")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_a_malformed_address(string? value) => Assert.False(Email.TryParse(value, out _));

    [Fact]
    public void Trims_surrounding_spaces() => Assert.Equal("ana@example.com", Email.Parse("  ana@example.com ").Value);

    // RFC 5321 lets the local part tell case apart, but in practice no provider does: the same address must match in
    // the listings, the mailbox and the idempotency fingerprint however it was written.
    [Fact]
    public void Stores_the_address_in_lowercase()
    {
        var email = Email.Parse("Ana.Perez@Empresa.CL");

        Assert.Equal("ana.perez@empresa.cl", email.Value);
        Assert.Equal(Email.Parse("ana.perez@empresa.cl"), email);
    }
}
