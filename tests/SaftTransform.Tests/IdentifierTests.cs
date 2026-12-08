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

    private static int? IbanLength(string country) => country switch { "BG" => 22, "DE" => 22, "SK" => 24, _ => null };

    /// <summary>Bank accounts are named after their IBAN, often glued to the currency or spaced irregularly.</summary>
    [Theory]
    [InlineData("Разплащателна сметка EURBG80BNBG96611020345678", "BG80BNBG96611020345678", true)]
    [InlineData("USDSK3112000000198742637541 (USD)", "SK3112000000198742637541", true)]
    [InlineData("BG80BNBG9661 1020 345678 евро", "BG80BNBG96611020345678", true)]
    [InlineData("сметка bg80 bnbg 9661 1020 3456 78", "BG80BNBG96611020345678", true)]
    [InlineData("Банка EURBG81BNBG96611020345678", "BG81BNBG96611020345678", false)]
    public void Iban_find_reads_glued_and_irregular_ibans(string text, string iban, bool valid)
    {
        var found = Assert.Single(Iban.Find(text, IbanLength));
        Assert.Equal(iban, found.Value);
        Assert.Equal(valid, found.IsValid);
        Assert.Equal(iban, Iban.Normalize(text.Substring(found.Index, found.Length)));
    }

    [Theory]
    [InlineData("BG12 SOFIA OFFICE NUMBER ONE")]   // words, not an IBAN
    [InlineData("BG80BNBG966110203456")]           // cut short
    [InlineData("XX80BNBG96611020345678")]         // no such IBAN country
    [InlineData("Каса в лева")]
    [InlineData("VAT DE123456789 and BG999000024 2026")] // a VAT number and the words after it
    public void Iban_find_ignores_what_is_not_an_iban(string text) => Assert.Empty(Iban.Find(text, IbanLength));

    [Fact]
    public void Iban_find_reports_a_typing_error_only_in_one_word_or_in_groups_of_four()
    {
        Assert.False(Assert.Single(Iban.Find("BG81 BNBG 9661 1020 3456 78", IbanLength)).IsValid);
        Assert.Empty(Iban.Find("BG81BNBG9661 1020 345678", IbanLength));
    }

    [Fact]
    public void Iban_find_reads_several_and_works_without_the_lengths()
    {
        var two = Iban.Find("BG80BNBG96611020345678 / DE89370400440532013000", IbanLength).Select(m => m.Value).ToList();
        Assert.Equal(new[] { "BG80BNBG96611020345678", "DE89370400440532013000" }, two);
        Assert.Equal("BG80BNBG96611020345678", Assert.Single(Iban.Find("EURBG80BNBG96611020345678")).Value);
    }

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
