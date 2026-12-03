using SaftTransform.Core.Reference;
using SaftTransform.Core.Sources.SoftwareA;

namespace SaftTransform.Tests;

/// <summary>The suggestions made from an import: NRA account, account type and what a printed party ID says.</summary>
public class MappingSuggesterTests
{
    private static ReferenceData R => ReferenceData.Current;

    [Theory]
    // The same code exists in the NRA chart.
    [InlineData("411", "Клиенти", "411")]
    [InlineData("4532", "Начислен ДДС за продажбите", "4532")]
    [InlineData("60206", "Счетоводни услуги", "60206")]
    // The longest leading part that exists.
    [InlineData("4112", "Клиенти в евро", "411")]
    [InlineData("45391", "ДДС за внасяне по ВОП", "4539")]
    [InlineData("50311", "Разплащателна сметка", "503")]
    [InlineData("602/1", "Счетоводни услуги", "60206")]
    // The 602 group exists only as five-digit accounts: the name decides, the specific rules first.
    [InlineData("602", "Наем на персонал", "60204")]
    [InlineData("602", "Наем на офис", "60202")]
    [InlineData("602", "Лизинг на автомобил", "60202")]
    [InlineData("602", "Freight", "60203")]
    [InlineData("6021", "Транспортни услуги", "60203")]
    [InlineData("602", "Абонамент за интернет", "60207")]
    [InlineData("602", "Застраховки", "60209")]
    [InlineData("602", "Разходи за външни услуги", "60212")]
    [InlineData("602", null, "60212")]
    [InlineData("601", "Канцеларски материали", "60104")]
    // Keywords of up to four letters must begin a word; longer stems may sit inside a compound.
    [InlineData("601", "Консумативи за магазина", "60104")]
    [InlineData("601", "Материали за завода", "60105")]
    [InlineData("601", "Топлоенергия", "60102")]
    [InlineData("602", "Телекомуникационни услуги", "60207")]
    [InlineData("602", "Поднаем на склад", "60202")]
    [InlineData("602", "Current account fees", "60212")]
    [InlineData("609", "Командировки", "60901")]
    // The NRA's special four-digit accounts are chosen only when the name says so.
    [InlineData("7031", "Приходи от услуги", "703")]
    [InlineData("7031", "Приходи от такси на Фондове", "7031")]
    [InlineData("4991", "Други кредитори", "499")]
    [InlineData("1391", "Резерви за пенсионни задължения", "1391")]
    public void SuggestNra_chooses_the_NRA_account(string account, string? name, string expected)
    {
        var (code, reasonBg, reasonEn) = MappingSuggester.SuggestNra(account, name, R);

        Assert.Equal(expected, code);
        Assert.False(string.IsNullOrWhiteSpace(reasonBg));
        Assert.False(string.IsNullOrWhiteSpace(reasonEn));
    }

    [Theory]
    [InlineData("сметка")]
    [InlineData("888")]
    [InlineData("8888")]
    public void SuggestNra_returns_null_when_there_is_no_NRA_account(string account)
    {
        Assert.Null(MappingSuggester.SuggestNra(account, "Нещо", R).Code);
    }

    [Fact]
    public void SuggestNra_does_not_read_fuel_into_the_word_shop()
    {
        Assert.Equal("60104", MappingSuggester.SuggestNra("601", "Консумативи за магазина", R).Code);
    }

    [Theory]
    // The individual chart's definition wins.
    [InlineData("401", "AP", "Bifunctional")]
    [InlineData("4532", "P", "Passive")]
    [InlineData("304", "A", "Active")]
    [InlineData("702", "A", "Active")]
    // Else the account class.
    [InlineData("101", null, "Passive")]
    [InlineData("121", null, "Active")]
    [InlineData("123", null, "Bifunctional")]
    [InlineData("201", null, "Active")]
    [InlineData("241", null, "Passive")]
    [InlineData("304", null, "Active")]
    [InlineData("411", null, "Bifunctional")]
    [InlineData("503", null, "Active")]
    [InlineData("602", null, "Active")]
    [InlineData("702", null, "Passive")]
    [InlineData("901", null, "Bifunctional")]
    [InlineData("", null, "Bifunctional")]
    public void AccountType_uses_the_definition_then_the_account_class(string account, string? definition, string expected)
    {
        Assert.Equal(expected, MappingSuggester.AccountType(account, definition));
    }

    [Theory]
    // A bare EIK.
    [InlineData("999000017", "999000017", "", "BG", "", false)]
    // BG + EIK (VAT registered), also with spaces and in lower case.
    [InlineData("BG999000017", "999000017", "BG999000017", "BG", "", false)]
    [InlineData(" bg 999 000 017 ", "999000017", "BG999000017", "BG", "", false)]
    // A foreign VAT number; Greece prints EL but the country is GR.
    [InlineData("DE123456789", "123456789", "DE123456789", "DE", "", false)]
    [InlineData("EL123456789", "123456789", "EL123456789", "GR", "", false)]
    // Two letters that are no country: the whole value stays.
    [InlineData("QQ12345", "QQ12345", "QQ12345", "", "", false)]
    // Digits that are no EIK / EGN.
    [InlineData("12345", "12345", "", "", "", false)]
    // The program's placeholder: 15 nines + its own party number.
    [InlineData("99999999999999900013", "", "", "", "13", true)]
    [InlineData("999999999999999", "", "", "", "", true)]
    // One digit repeated.
    [InlineData("111111111", "", "", "", "", true)]
    [InlineData("999999999", "", "", "", "", true)]
    public void ReadId_tells_what_a_printed_party_id_is(string raw, string registration, string vat, string country, string internalCode, bool placeholder)
    {
        var facts = MappingSuggester.ReadId(raw, R);

        Assert.NotNull(facts);
        Assert.Equal(new MappingSuggester.IdFacts(registration, vat, country, internalCode, placeholder), facts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ReadId_of_nothing_is_null(string? raw)
    {
        Assert.Null(MappingSuggester.ReadId(raw, R));
    }

    [Theory]
    [InlineData("1111111111")]
    [InlineData("0000000000")]
    [InlineData("000000000")]
    [InlineData("BG000000000")]
    public void ReadId_treats_repeated_digits_as_a_placeholder(string raw)
    {
        var facts = MappingSuggester.ReadId(raw, R)!;

        Assert.True(facts.IsPlaceholder);
        Assert.Equal("", facts.Registration);
    }
}
