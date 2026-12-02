using SaftTransform.Core.Identifiers;

namespace SaftTransform.Tests;

public class IdentifierTests
{
    [Theory]
    [InlineData("999000009", true)]
    [InlineData("999000017", true)]
    [InlineData("123456789", false)]
    [InlineData("20612345", false)]
    [InlineData("BG999000009", false)]
    public void Eik_check_digit(string eik, bool valid) => Assert.Equal(valid, Eik.IsValid(eik));

    [Theory]
    [InlineData("9952310000", true)]
    [InlineData("8503151236", false)]
    [InlineData("0101010101", false)]
    public void Egn_check_digit(string egn, bool valid) => Assert.Equal(valid, Egn.IsValid(egn));

    [Theory]
    [InlineData("BG80BNBG96611020345678", true)]
    [InlineData("BG80 BNBG 9661 1020 3456 78", true)]
    [InlineData("BG80BNBG96611020345679", false)]
    [InlineData("IBAN-SAMPLE", false)]
    public void Iban_checksum(string iban, bool valid) => Assert.Equal(valid, Iban.IsValid(iban));

    [Theory]
    [InlineData("10999000009", true)]
    [InlineData("11DE123456789", true)]
    [InlineData("0", true)]
    [InlineData("00533435789", false)]
    [InlineData("SupplierID2", false)]
    public void Party_id_syntax(string id, bool valid) => Assert.Equal(valid, PartyId.Check(id).IsValid);

    [Fact]
    public void Party_id_is_suggested_from_the_registration_number()
    {
        Assert.Equal("10999000009", PartyId.Suggest("999000009", "BG"));
        Assert.Equal("10999000009", PartyId.FromEik("999000009"));
    }
}
