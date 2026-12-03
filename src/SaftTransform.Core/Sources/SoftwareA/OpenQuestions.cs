namespace SaftTransform.Core.Sources.SoftwareA;

/// <summary>
/// The rules about software A's exports that the accountants have not confirmed yet. They are asked in
/// <c>docs/For_Confirmation.md</c> under the same numbers. A monthly file that relies on one of them gets the warning
/// <c>SA-Q&lt;n&gt;</c> naming the documents or accounts concerned (<see cref="Assembler"/>), so nobody takes an
/// assumption for a confirmed rule. When a question is answered, its rule is changed or kept in the code and its entry
/// is removed here; the warning then disappears.
/// </summary>
public static class OpenQuestions
{
    /// <param name="Id">Q1 … Q10, as in docs/For_Confirmation.md.</param>
    /// <param name="RuleBg">What the program does until the question is answered.</param>
    public sealed record Question(string Id, string TitleBg, string TitleEn, string RuleBg, string RuleEn);

    public static IReadOnlyList<Question> All { get; } = new Question[]
    {
        new("Q1", "Колона 23 на дневника за продажби", "Sales ledger column 23",
            "колона 23 (чл. 69, ал. 2 — място на изпълнение извън страната) се подава с данъчен код 100218; кодовете на всички колони са по прочита на фирмата на формата на НАП.",
            "column 23 (art. 69(2) — place of supply outside Bulgaria) is reported with tax code 100218; the codes of all columns are the firm's reading of the NRA format."),
        new("Q2", "Протоколи", "Protocols",
            "сметката на фактурата е разчетната сметка на контрагента, а сметката на редовете — от фактурата на контрагента със същата основа или най-често използваната от него сметка.",
            "the invoice account is the party's settlement account, and the line account comes from the party's own invoice with the same base, or is the account it uses most."),
        new("Q3", "Количества и единични цени", "Quantities and unit prices",
            "при включена опция „Количество 1, когато липсва“ редовете без количество се подават с количество 1 и единична цена = стойността (и при продукт „0“).",
            "with the option 'Quantity 1 when unknown', lines without a quantity are reported with quantity 1 and unit price = amount (also with product '0')."),
        new("Q4", "Контрагенти без ЕИК, ЕГН или ДДС номер", "Parties without an EIK, EGN or VAT number",
            "подават се с вътрешен код: 14 + държавата + кода им в програмата, или 15 + кода, ако държавата не е известна.",
            "they are reported with an internal ID: 14 + country + their code in the program, or 15 + the code when the country is unknown."),
        new("Q5", "Подсметки на 601, 602, 606 и 609", "Sub-accounts of 601, 602, 606 and 609",
            "подсметките са отделни сметки в SAF-T, а петцифрената сметка по НАП е избрана по ключови думи в името им.",
            "the sub-accounts are separate SAF-T accounts, and their five-digit NRA account is chosen by keywords in their name."),
        new("Q6", "Валутни сметки", "Currency accounts",
            "„Колич.“ на тези сметки се чете като сумата във валута, а валутата — от „Мярка“ или от сметката.",
            "'Колич.' on these accounts is read as the amount in foreign currency, and the currency comes from 'Мярка' or from the account."),
        new("Q7", "Разходи в статии за плащане", "Expenses inside payment articles",
            "редовете с разходни сметки в статия за плащане (напр. банкови такси) не са редове на плащането — остават само в главната книга.",
            "expense lines inside a payment article (e.g. bank fees) are not payment lines — they stay in the general ledger only."),
        new("Q8", "ДДС по сметка 4536", "VAT on account 4536",
            "документите с ДДС по 4536 са само в главната книга; фактура се подава, когато документът е в дневника за покупки.",
            "documents with VAT on 4536 appear in the general ledger only; an invoice is reported when the document is in the purchase ledger."),
        new("Q9", "Сметка 489", "Account 489",
            "в номенклатурата на НАП няма 489; сметката по НАП е тази от „Съпоставяне“ › „Сметки“ и не е потвърдена.",
            "the NRA chart has no 489; the NRA account is the one under 'Mapping' › 'Accounts' and it is not confirmed."),
        new("Q10", "Името на програмата и окончателният набор отчети", "The program's name and the final export set",
            "програмата е наречена „Счетоводен софтуер А“; разпознават се шестте отчета от образците.",
            "the program is called 'Accounting software A'; the six reports of the samples are recognised."),
    };

    /// <summary>VAT ledger columns whose default tax code is in question (Q1): "sales:23".</summary>
    public static IReadOnlySet<string> UnconfirmedColumns { get; } = new HashSet<string>(StringComparer.Ordinal) { "sales:23" };

    public static bool IsOpen(string id) => All.Any(q => q.Id == id);

    public static Question Get(string id) => All.First(q => q.Id == id);
}
