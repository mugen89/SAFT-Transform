# Accounting software A — report parsers and monthly file

> **Status.** Built from one set of sample exports (one client, January 2026, received 2026-12-03). The layouts
> below describe those files; the exports may still change when the accountants settle on the final reports.
> Assumptions are marked ⚠ and collected again under [Open questions](#11-open-questions-for-the-accountants), numbered
> as in [For_Confirmation.md](../For_Confirmation.md). Until one is answered, the app flags every monthly file that
> relies on it (`SA-Q1` … `SA-Q9`).
>
> **Privacy.** Real exports and the client database never go into this repository: the sample folder and `*.db`
> are in `.gitignore`. Tests, screenshots and the examples below use synthetic data only
> (`src/SaftTransform.Core/Samples/SoftwareADemo.cs`).

"Software A" stands for the firm's accounting program until its name is confirmed. Each client stores the
profile `software-a`; another program gets its own profile, parsers (`Core/Sources/<Program>/`) and navigation
group in the app, so the programs stay apart.

## 1. Where things are

| Part | Code |
|---|---|
| Reading spreadsheets (.xls, .xlsx, .xlsm) | `Core/Sources/SourceTable.cs` — `SourceTableReader`, `SourceText` |
| Recognising a report | `Core/Sources/SoftwareA/ReportReader.cs` |
| Parsers and report models | `ChartParser.cs`, `TrialBalanceParser.cs`, `JournalParser.cs`, `VatLedgerParser.cs`, `Reports.cs` |
| VAT ledger columns → NRA tax codes, document types | `VatColumns.cs` |
| One import (all files of a folder) and the checks between reports | `SourceSet.cs`, `SourceChecks.cs` |
| What an import stores for the client | `MappingSuggester.cs` |
| Client database | `Core/Storage/ClientDb.cs`, `ClientRecords.cs` |
| Monthly SAF-T file | `Assembler.cs`, `ClientMaps.cs`, then `Core/Building/ReportBuilder.Build` |
| Workflow shared by the app and the CLI | `SourceWorkflow.cs` |
| Excel workbooks for the missing data | `Core/Storage/ClientWorkbooks.cs` |
| Invoice lines saved in the program | `InvoiceLineEdits.cs` |
| Where a finding is fixed (double click in the app) | `FixTargets.cs` |
| App pages | `App/Views/ClientsPage`, `App/Views/SoftwareA/SaImportPage`, `SaMappingsPage`, `SaMonthPage` |
| CLI | `saft source-build`, `saft client-import` (`Cli/Commands.cs`) |

## 2. Workflow

1. **Import reports** (app: *Accounting software A › Import reports*). Every spreadsheet of the folder is read,
   recognised and parsed. Each report is checked on its own (`SA-CH-`, `SA-TB-`, `SA-J-`, `SA-L-`), then the
   reports are checked against each other (`SA-X-`). *Import into client* then:
   - finds the client by the EIK of the chart of accounts, or creates it (name and EIK from the chart);
   - stores the accounts, parties and report keys the import contains (`MappingSuggester.Learn`);
   - adds the valid IBANs found in the names of the bank accounts (group 50) to an empty header. An IBAN may be
     glued to the currency ("EURBG…") or spaced irregularly; its length comes from the NRA list of IBAN formats.
     One with wrong check digits is not taken (`SA-X-IBAN`); one the header lacks is `SA-B-IBAN` (section 10);
   - records the files (name, hash, period) in the import history and remembers the folder.
2. **Mapping** (*Mapping*). Review what the import suggested: the NRA account, type, sub-account handling and
   currency of each account; the parties' identification and address; the products; the tax code of each
   ledger column; the decisions taken so far. Each table also goes to Excel and back (section 9). Each account
   shows why it has its NRA account and how sure that is (section 6.1); for a chart that does not follow the
   national one, an AI assistant or another client's mapping helps (section 9).
3. **Monthly file** (*Monthly file*). `Assembler` builds the SAF-T `AuditFile` for one month from the reports
   and the stored data (`SA-B-`). Then the client's decisions are applied, and `ReportBuilder.Build` prepares,
   validates (the rules of steps 1–2), writes the XML and checks it against the XSD.
   - A finding can be acknowledged, or answered with a value (section 8).
   - A double click (or Enter) on a finding opens the place where it is fixed, at its row and field
     (`FixTargets`): the counterparty register, *Mapping* (accounts, parties, products), *Invoice lines*, *Clients*.
   - A finding with no such place (a question to decide, a matter of the reports, a note) opens its review
     (`FindingReview`): the report rows behind it, read again from the file (`FindingEvidence`: the whole document of a
     journal row, an account with its sub-accounts, the rows that share a duplicate or a placeholder ID, the top of a
     file; a file changed since it was loaded is said), what to do, and the decision. Previous and next go through the
     list as it is filtered; the month is built again when the review closes. The tax codes of documents are decided
     there one after another ("Fix all at once").
   - Missing data goes in through those pages or the workbooks; the invoice lines' quantities and prices also
     under *Monthly file › Invoice lines* (section 9.1).
   - The XML is written to the client's output folder (else the general setting, else the reports' folder) and
     handed to *Build & sign* for signing.
   - *Log for analysis* (`IssueLog.cs`) writes the findings to a Markdown file for working out how to resolve them:
     counts by kind and by code, the parties without an address with what their own data says (kind of number,
     VAT prefix, legal form, script, country hint, register match), the invoice lines by account and product, the
     decisions and every finding. By default `LogMasker` hides names and numbers: parties become `P-<record>`, their
     numbers `#P-…` and `BG#P-…`, and the company `[фирмата]`; IBANs, e-mail addresses, VAT numbers and valid EGN,
     LNC and EIK numbers are hidden by pattern. Amounts, accounts, dates, document numbers and placeholders stay.

CLI (same code path):

```
saft source-build <folder | report.xls ...> --month <yyyy-MM> [--db <file.db>] [--client <EIK>] [--out <folder>]
                  [--excel <out.xlsx>] [--issues <report.xlsx>] [--workbooks <folder>] [--log <file.md> [--no-mask]]
                  [--allow-errors] [--summary] [--lang en]
saft client-import <workbook.xlsx ...> --client <EIK> [--db <file.db>] [--lang en]
```

## 3. Reading the files

- `SourceTableReader` reads `.xls` (BIFF8, as exported), `.xlsx` and `.xlsm` with ExcelDataReader. Only the
  first sheet with data is read (`SA-SHEETS` when there are more).
- Cells keep their type: numbers are `double` and dates are `DateTime`. Text such as "01.01.2026" is parsed
  with Bulgarian formats.
- Money is rounded to 2 decimals and quantities to 4 (`SourceText.Money` / `Quantity`, midpoint away from zero).
- Header labels are compared by a folded key (`SourceText.Key`): lower case, without spaces, `.`, `-`, `_`
  and `:`, with Latin look-alike letters turned Cyrillic. So "Код подсм." = `кодподсм`, and "Дт Сметка"
  typed with a Latin "a" still matches.
- Every finding points to "file!row" (Excel row number) and, where it helps, the column.

### Recognising a report (`ReportReader.Detect`, first 12 rows)

| Kind | Recognised by |
|---|---|
| Individual chart of accounts | text "ИНДИВИДУАЛЕН СМЕТКОПЛАН" |
| Trial balance | text "ОБОРОТНА ВЕДОМОСТ" |
| Sales ledger | "ДНЕВНИК ПРОДАЖБИ" or "ДНЕВНИК ЗА ПРОДАЖБИТЕ" |
| Purchase ledger | "ДНЕВНИК ПОКУПКИ" or "ДНЕВНИК ЗА ПОКУПКИТЕ" |
| Journal | a header row with `ID`, `СС` and `Папка` |
| Chart of accounts (list) | a header row with `Сметка` and `Код подсм.` |

Anything else is skipped with `SA-KIND`. The order matters: the titles are tested before the header rows.

## 4. The reports

### 4.1 Chart of accounts — variant 1, flat list (`ChartParser.ParseList`)

- Title row: "<company>. Сметкоплан" (the company name is taken from it).
- Header: `EIK | Сметка | Име на сметка | Код подсм. | Име на подсметка`.
- One row per sub-account, or per account without sub-accounts. **It lists the whole standard chart**, used or
  not, so only the accounts that have data elsewhere are stored for the client.
- **Quirk:** sub-account names are cut at 20 characters (`ChartParser.ListNameLength`, `SA-CH-TRUNC`). The full
  names come from the journal and the trial balance, which win (section 6).
- The EIK column gives the client (`SA-CH-EIK` when it is invalid or there are several).

### 4.2 Chart of accounts — variant 2, individual chart (`ChartParser.ParseIndividual`)

- Title "ИНДИВИДУАЛЕН СМЕТКОПЛАН към dd.MM.yyyy".
- Two header rows (the labels are split over them), then a row with the column numbers 1–8, then one row per
  **used** account.
- Columns: `№ | Сметка | Наименование | Деф. | Вид | Аналитичност | Метод на изписване | Период на преоценка`.
  - `Деф.` is the account type: А/П (bifunctional), А (active), П (passive), in Cyrillic or Latin letters.
    Anything else gives `SA-CH-DEF`.
  - `Вид`: "Ст." (value only) or "Кол." (with quantities).
  - `Аналитичност`: "Крайна" (no sub-accounts) or "Аналитична".
- Used for the account type and as a check that the accounts in use are known (`SA-X-CHIND`).

### 4.3 Analytical trial balance (`TrialBalanceParser`)

- Title "АНАЛИТИЧНА ОБОРОТНА ВЕДОМОСТ"; the row above it is the company name.
- Period "за период от: 01.01.2026 до: 31.01.2026 г." (`SA-TB-PERIOD` when missing).
- "Без нулеви …" says that zero rows are left out.
- **Quirk:** the printed header has 8 labels but the data has 10 columns:
  `account | "account name\sub name" | analytic path | sub code | opening Dt | opening Kt | turnover Dt | turnover Kt | closing Dt | closing Kt`.
  The parser anchors on the **analytic path column** found in the data, not on the header:
  - the first column (1–5) whose text starts with `\` in a row that starts with an account number;
  - the name column is the one to its left, the sub code the one to its right, then the six amounts.
- Analytic path: `\` = the account row, `\5` = sub-account 5, `\5\2` = a second-level sub-account, kept as
  "5/2" (`SA-TB-LEVEL2`).
- The totals row starts with "Общо" in the name column and has no account number.
- **Quirk:** the account row shows the **net** balance, while its sub-accounts keep debit and credit balances
  apart (`SA-TB-NET`, informational). SAF-T takes the net balance for the account and the per-party balances
  from the sub-accounts.
- Checks:
  - opening + turnover = closing per row (`SA-TB-ARITH`);
  - the sub-accounts add up to the account row (`SA-TB-SUM`);
  - debit = credit for opening, turnover and closing (`SA-TB-BAL`);
  - the accounts add up to the totals row (`SA-TB-TOTAL`).

### 4.4 Journal — "Хронология" (`JournalParser`)

- One header row:
  `ID | СС | Папка | Код.док. | Документ | Номер | Дата | ИН ЗДДС | Контрагент | Сч.Дата | Операция`, then a
  **debit block**, then a **credit block**, then `Коментар`.
  - Debit block: `Дт Сметка | Име на сметка | Дт Подсм. ниво 1 | Име подсметка ниво 1 | Дт Партида | Дт Колич. | Мярка | Дебит`.
  - Credit block: the same with `Кт …` and `Кредит`.
  - Columns are found by label inside their block, so the order may change.
  - Unknown columns give `SA-J-EXTRA`, a warning when they are second-level sub-accounts (not supported).
- **Each row holds two independent lines**, a debit side and a credit side. Their amounts may differ and one
  side may be empty, so every side becomes its own `JournalLine`.
- **Article = (ID, СС).** ID is the document and СС the article within it. All articles balance
  (`SA-J-BAL` otherwise). The export keeps an article's rows together (`SA-J-SPLIT` when it does not).
- `Сч.Дата` is the posting date and decides the month. `Дата` is the document date.
- `Код.док.` is the program's own document code (not the NRA's). Known values:
  - 1 = invoice → 01;
  - 2 = debit note → 02;
  - 3 = credit note → 03;
  - 9 = protocol → 09;
  - 800 = VAT closing.

  ⚠ Other codes are not mapped; a document with another code that sits in a VAT ledger gets its type from the
  ledger.
- **`ИН ЗДДС` (party ID) comes in three forms** (`JournalParser.PartyIdOf`):
  - **text**: a VAT number or EIK, e.g. "RO12345678" or "BG123456789". This is used.
  - **a long number stored as a double**: the program's 20-digit placeholder for parties without an ID
    ("999…9" + party number). Excel kept only 15 significant digits, so the party number is lost
    (`SA-J-MANGLED`). Such a party is recognised by its sub-account instead.
  - **a short number**: often a placeholder typed by hand ("1111111111"). `SA-J-NUMID` is a warning when one
    digit is repeated or the same ID has several party names.
- `Партида` (open item) links an invoice to its payments; it is used for `PaymentLine/SourceDocumentID`.
- `Колич.` + `Мярка`: a quantity, or **on currency accounts an amount in foreign currency** (section 6.3).
- Lines with amount 0 are left out of the general ledger (`SA-J-ZERO`), unless a VAT ledger document points to
  the article (`SA-B-ZERO-KEPT`).
- Negative amounts keep their sign (red reversals, credit notes, offsets; `SA-J-NEG`).
- Other checks:
  - a number such as "05/207" with an impossible year (`SA-J-NUMYEAR`);
  - the same document type + number + date under several IDs (`SA-J-DOCDUP`);
  - posted more than 92 days after the document date (`SA-J-LATE`).

### 4.5 VAT ledgers — "Дневник продажби" / "Дневник покупки" (`VatLedgerParser`)

- Title rows: the company, the title, and the tax period as "1`2026г." (month`year).
- **No header labels:** one row holds the NRA column numbers `1 … 8, 8a, 9 … 25` (sales) or `… 15`
  (purchases), with a Latin or Cyrillic "a". Columns are found by number, so a reordered export still reads
  correctly.
- Then one row per document, and the totals row whose column 3 starts with "Суми" ("Суми дневник").
- Fields used:

  | Column | Meaning |
  |---|---|
  | 1 | sequence number |
  | 3 | document type name, mapped by `VatColumns.DocType` (section 7.3) |
  | 4 | document number |
  | 5 | document date |
  | 6 | party ID |
  | 7 | party name |
  | 8 | description |
  | 9+ | amounts |

  ⚠ Columns 2 and 8a are not understood. Non-zero values are kept and reported with `SA-L-OTHER`.
- **Placeholder party ID:** `999999999999999` + the program's party number (`VatLedgerParser.PseudoIdPrefix`,
  `SA-L-PSEUDO`). It identifies the party inside the program, so it is kept as the party's program code.
- Document number matching: leading zeros and case are ignored (`SourceChecks.DocNumberKey`).
  "0000000042" = "42".
- Checks:
  - the documents add up to the totals row (`SA-L-TOTAL`);
  - base × rate = VAT for the fixed-rate columns (`SA-L-RATE`);
  - a base without VAT, or VAT without a base (`SA-L-NOVAT`, `SA-L-VATONLY`);
  - the sales totals: column 9 = 11+13+14+17+19+20+21 (`SA-L-SUM9`) and column 10 = 12+15+16+18 (`SA-L-SUM10`);
  - party IDs: check digit of a VAT number, a valid EIK/EGN (`SA-L-PARTY`);
  - duplicates (`SA-L-DUP`).

## 5. Checks between the reports (`SourceChecks`, `SA-X-`)

They need no client data, so they run right after reading:

- **Same company:** the company names printed in the reports (`SA-X-COMPANY`). The EIK is checked against the
  client when the file is built (`SA-B-EIK`).
- **Charts:** accounts and sub-accounts in use but missing from the chart (`SA-X-CHART`, `SA-X-CHSUB`; the chart
  is usually older than the data); accounts missing from the individual chart (`SA-X-CHIND`).
- **Trial balance ↔ journal:** the turnover of every account and sub-account over the trial balance period
  (`SA-X-TBJ`, `SA-X-TBJ-OK`). When there are differences and the journal starts later than the trial
  balance, `SA-X-TBPART` says that this is the likely cause. Without differences it is not raised.
- **VAT ledger ↔ journal:**
  - every ledger document must have a journal article with the same number and date (`SA-X-LJ`);
  - the other way round, journal documents of the month that a ledger should contain (`SA-X-JL`). These are
    codes 1, 2, 3 and 9 that touch 4532 (or invoices and notes with a debit on 411) for sales, and those with a
    debit on 4531 for purchases;
  - ledger VAT = turnover of 4532 / 4531 without the VAT closing (`SA-X-VAT`);
  - VAT on 4536 (deferred tax credit) that is not in the purchase ledger (`SA-X-4536`, informational).
- **VAT closing:** an article whose lines are all on 453x is the VAT settlement, not a document, when it has
  the comment "Приключване на ДДС", code 800, or no number.
- **Party names:**
  - one sub-account with several names (`SA-X-SUBNAME`);
  - one name on several sub-accounts of an account (`SA-X-SAMENAME`). It may be the same party twice; merge it
    under *Mapping › Parties*.

## 6. Client database and what an import stores

`Data\SaftTransform.db` (SQLite) next to the executable, so the program stays portable. When that folder is
read-only, `%LOCALAPPDATA%\SaftTransform\Data\` is used instead; the Clients page shows which. The tables are:

| Table | Contents |
|---|---|
| `clients` | name, EIK, profile, notes, the SAF-T header (JSON), options (JSON: last folder, output folder, quantity-one switch, journal IDs per folder, tax code overrides, customer/supplier prefixes, the name of its folder of files (section 13), the code its AI workbooks carry, the company names its reports print) |
| `accounts` | per client account (or "602/4" sub-account): name, NRA account, type, sub-account handling, currency, meaning of "Колич.", confirmed, origin (auto / user / import) |
| `parties` | name, registration number, VAT number, country, address, SAF-T ID override, related party, program code, currency, confirmed, notes, where the registration number, the VAT number and the address came from |
| `party_keys` | how the reports name a party: kind + key, e.g. `sub` 411/17, `id` BG123456789, `name` (folded name) |
| `products` | per product code: default account, description, goods/services, CN code, unit, group |
| `resolutions` | decisions: issue key, action (ignore / value), value, note, date |
| `imports` | import history: file, kind, period, hash |
| `invoice_lines` | invoice lines imported from the workbook (section 9) |
| `registry` | the shared counterparty register: numbers, name, country, address, where it came from, the VIES result and when it was checked |

**Rule:** an import only adds. Rows the user confirmed, or that came from the user or a workbook, are never
overwritten. A row made automatically and never touched (`origin = auto`, not confirmed) is offered again when a
newer import suggests something different.

**Where a party's data came from** (`reg_source`, `vat_source`, `address_source`; shown on *Counterparty register ›
The client's counterparties*): `reports` (the import), `excel` (the parties workbook), `user` (typed in the program),
`vies`, `ai` (an AI workbook, after review) or `registry` (the shared register). `ClientDb.SaveParty` sets them: an
empty value has no source, an unchanged value keeps its source, and a changed or new value gets the source of the
step that changed it, else `user`. Schema 3 adds the columns and fills them for the parties saved before: a register
entry filled from VIES with the same city gives the address `vies`, a report key equal to a number gives `reports`;
the rest stay unknown.

**The company names the reports print** are remembered at each import (`SourceWorkflow.RememberNames`). A report
without a chart of accounts has no EIK, so its company name tells whose it is: reports that name another company are
imported or built only after a confirmation, and the build reports them (`SA-B-CLIENT`) unless the name is the
client's or one remembered for it.

### 6.1 Accounts (`MappingSuggester.SuggestAccounts`)

- **Name:** chart, trial balance, then journal for accounts. For sub-accounts the journal comes first, then the
  trial balance, then the chart (which cuts at 20 characters).
- **NRA account:** the same code when the NRA chart has it, else the longest leading part it has (4112 → 411).
  - The groups 601, 602, 606 and 609 exist only as five-digit accounts (60201 …). There the name decides by
    keywords (Bulgarian and English: materials, fuel, electricity, rent, hotel …), with the group's "other"
    account as the fallback. The first matching rule wins.
    - A keyword of up to four letters must begin a word: "газ" is not found in "магазин", "вода" not in
      "завода", "rent" not in "current".
    - A longer stem may sit inside a compound: "енерги" in "топлоенергия", "комуникац" in
      "телекомуникационни".
  - The NRA's specialised four-digit accounts (1391 pension, 4491 credit, 4991 fund, 6071 reserve, 7031 fund)
    are chosen only when the client's account name contains that word; otherwise the three-digit parent is used.
  - ⚠ Example from the samples: 7031 (an ordinary sales analytic there) → 703.
- **Type:** `Деф.` of the individual chart, else by account class (settlements and the current result are
  bifunctional, depreciation passive …).
- **Sub-accounts** (`Analytics`):

  | Value | Meaning | Default |
  |---|---|---|
  | `customers` | the sub-accounts are customers | prefixes 411, 412, 413 (client option) |
  | `suppliers` | the sub-accounts are suppliers | prefixes 401, 402, 403 |
  | `split` | each sub-account is a SAF-T account of its own ("602/4") with its own NRA account | classes 6 and 7 |
  | `merge` | the sub-accounts are summed into the account | other accounts with sub-accounts |

  ⚠ The defaults suit the samples (602/16 → 60202, 602/24 → 60203, 609/5 → 60901 by name).
- **Why and how sure** (`AccountAdvice.Why`; *Mapping › Accounts*, column "Why and how sure"):

  | Certainty | When |
  |---|---|
  | Exact | the NRA chart has the same number |
  | By number | by the leading digits (4112 → 411) |
  | Guess | by a keyword of the name, the group's "other" account, a specialised account set aside, a sub-account taking its account's, or a proposal the program would not make any more |
  | None | no NRA account (with what the program would propose), or one the chart does not have |
  | Chosen | set by hand (origin `user`), from the accounts workbook (`import`), copied from another client (`copy`), from an AI's answer (`ai`), or a guess the user confirmed |

  The origin (`AccountOrigins`) follows what changed the row and is stored when the row is saved; confirming does
  not change it. *Only to check* shows the guesses, the rows without an NRA account and the doubtful ones (§7.1).
  *NRA account…* searches the NRA chart by the start of the code or by words of the name and group (`NraSearch`)
  and sets the NRA account, the type or both for all the selected rows at once (type: kept, by the NRA account
  chosen, or given).

### 6.2 Parties (`MappingSuggester.Learn`)

Parties are taken from three sources, in this order:

1. the sub-accounts of customer and supplier accounts. The party ID of the journal articles on a sub-account is
   used only when the article touches no other party sub-account (an offset has two);
2. the VAT ledger rows (ID, placeholder ID, name);
3. the text IDs of journal articles that are not on a party sub-account (e.g. cash sales).

A party is found again by key: sub-account, then ID, then folded name. An ID is read as:

- BG + EIK → VAT-registered;
- a bare EIK or EGN (check digits verified);
- a foreign VAT number → country from the prefix, EL → GR;
- the placeholder 999…9 + program number → program code.

Repeated digits ("1111111111", "0000000000", "BG000000000") identify nobody and are never used as a key,
although some of them pass the EIK or LNC checksum. Without this rule, private customers typed as 1111111111 would
be merged into one party.

The SAF-T party ID is chosen in this order (`ClientMaps.SaftId`/`InternalId`):

1. the user's override;
2. a value derived from the VAT number;
3. a value derived from the registration number;
4. otherwise an internal ID: `14` + country + the program's code when the country is known, else `15` + code
   (`SA-B-PARTY-INT`). The code is the party's number in the program, or `P` + the party's row number in the
   database.

### 6.3 Currency accounts (`MappingSuggester.DetectCurrencies`)

On currency accounts "Колич." is the amount in the foreign currency, not a quantity (USD in the samples).

- Lines whose "Мярка" names a currency give that day's rate: the median of the day's amount ÷ "Колич.".
- An account is in that currency when at least 3 lines and 60 % of its "Колич." values follow the rate within
  2 % (±5 days).
- Lines with "Колич." = amount are euro lines and do not count against it (mixed accounts such as a euro bank
  account next to a USD one).
- In SAF-T such a line gets `CurrencyCode` and `CurrencyAmount`. The currency is the one in the line's "Мярка",
  else the account's; a euro line has none (`Assembler.Money`).
- ⚠ The samples: 304x, 4012, 4112, 5041x, 5048, 509x and 702x/7031 are detected as USD; 5049 and 50410 have euro
  lines (Q6).

## 7. The monthly file (`Assembler`)

### 7.1 Header, accounts and balances

- The header is the client's stored header. The period is the month and `SelectionCriteria` covers it.
- `SA-B-HDR` when the address, bank account or "part of a group" is missing.
- The general ledger holds every journal article posted in the month. One transaction per article (ID-СС); the
  journal is the folder "Папка". Each folder gets a stable journal ID, stored in the client options.
- **Balances:**
  1. the trial balance of exactly that month (`SA-B-TB`);
  2. else the opening of the latest earlier trial balance plus the journal postings up to the month
     (`SA-B-TBJ`);
  3. else the sum of all journal postings (`SA-B-NOTB`).

  With the month's own trial balance, opening + the month's journal turnover must give its closing balance
  (`SA-B-TBDIFF`).
- Customer and supplier balances come from the sub-accounts.
- **Doubtful mappings** (`AccountAdvice`): warnings with a key, acknowledged per account and value, that open the
  row in *Mapping › Accounts*:
  - `SA-B-ACC-CLASS`: the NRA account is of another class than the account (6… → 7…). A class the NRA chart does
    not have (a client's class 8) is not compared.
  - `SA-B-ACC-PARTY`: customers on an NRA account outside the settlement accounts (class 4) or in the suppliers'
    group 40; suppliers outside class 4 or in the customers' group 41.
  - `SA-B-ACC-SIDE`: a credit balance on an active account or a debit balance on a passive one (the closing balance
    first, then the opening one).

  The program's own proposals never cross a class: these catch the choices made by hand, in a workbook, by copying
  or by an AI, above all in a chart that does not follow the national one. Only stored rows are checked.
- Customers and suppliers come from the client's data, not from a sheet row. The validator's findings on them
  (`REQ` "Fill in 'City'", …) name the party in the *Location* column.

### 7.2 Invoices

One SAF-T invoice per row of the month's VAT ledger. The journal article is found by document number and date.
`SA-B-INV-NOGL` is raised when there is none (an invoice must point to a GL entry); `SA-B-INV-MONTH` when it was
posted in another month.

- **Header account / party:** the settlement lines of the article are the customer (or supplier) account, else
  cash, else the other side. The party comes from the sub-account, else from the article's ID or name.
- **Lines**, in order of preference:
  1. **stored invoice lines**: imported with the workbook (section 9) or saved under *Monthly file › Invoice
     lines* (section 9.1). Each line goes to one of the document's ledger columns:
     - to the column with the line's tax code, or else to the document's only column;
     - if the line names a different code, the ledger's code replaces it (`SA-B-INV-IMPCODE`);
     - the column's VAT is then spread over its lines, and each column's lines must add up to its base
       (`SA-B-INV-IMPSUM`, which lists every column that differs);
     - a line that fits no column (several columns and no matching code), or a column left without lines, would
       lose VAT. The workbook's lines are then not used for that document, and the next two sources apply
       (`SA-B-INV-IMPTAX`).

     The ledger wins because the VAT return was filed from it. A column's code is changed under *Mapping ›
     Ledger columns*; a document without VAT gets its own code by a decision (section 8).
  2. **the article's base lines**: the non-settlement lines without 453x. With several tax codes, each ledger
     column must match the sum of whole lines.
  3. **one line per ledger column** when the article has no base lines or they do not match the ledger
     (`SA-B-INV-COLS`).
- **Tax codes** come from the ledger columns (section 7.3), or from a decision for this document (section 8).
  - The VAT of a column is spread over its lines in proportion to their amounts; the rounding difference goes
    to the largest line.
  - A VAT column shared by several bases (13 and 14 → 15) is split by base × rate.
- **Protocols, customs declarations** (only VAT postings, no base lines; `SA-B-PROTOCOL`):
  - header account = the party's supplier (or customer) account;
  - line account = the base account of the party's own invoice with the same base, nearest in date; else the
    base account the party's invoices use most; else 4531 / 4532.

  ⚠ To be confirmed (Q2).
- **Products:** the line's product is
  1. the imported line's product code; else
  2. the default product of the line's account (or "account/sub").

  Product "0" is allowed only where the NRA allows it:
  - sales: invoice types 81, 82 and 09;
  - purchases: classes 6 and 2, settlements (4…) and protocols.

  Otherwise `SA-B-PRODUCT`. Unknown imported codes give `SA-B-PRODUCT-CODE`.

  The products are the client's own list (*Mapping › Products*), stored once and used every month.
  *Add what the month needs* (`ProductNeeds.ForMonth`) adds at once a product for every account without one
  (code = account, named after it) and for every unknown imported code (used only by its code, named after its
  first line), and shows only the products to fill in (`ProductNeeds.Missing`: description, CN code, unit).
  Defaults:
  - goods or services by the account's NRA account: 701, 702, 705, 706 and 30x are goods; other 70x services;
  - services get CN code 00000000 and the unit "piece" (H87) where these are empty.

  *CN code…* looks the code up in the NRA's CN8 list (`CnSearch`: by the start of the code, or by words of the
  name and the heading) for the selected products. A build with unsaved mapping changes asks to save them first.

  *Fill in with AI (Claude, ChatGPT)*, for long product lists:
  1. *Export for AI* (`ProductAiWorkbook.Export`) writes the products shown that lack something (all shown when
     none does, for a check). It names no client and holds no amounts: only the products, their accounts and the
     NRA's lists. Sheets:
     - "Продукти за AI": columns A–H of the products workbook, then *Certainty*, *Note or question* and
       *Other possible codes*;
     - "КН8": every CN8 code with its section, chapter and heading (heading = the first four digits; the NRA
       list leaves 274 headings without a name), plus 00000000 and 0;
     - "Мерни единици": the units, the common ones first;
     - "Указания": the rules, quoting the NRA's notes.
  2. *AI templates* (`AiTemplates`): prompts to paste with the workbook, or to save as a Claude skill
     (`<name>/SKILL.md` in a zip). There are four built-in ones (basic; many shop items; a product for a whole
     account, where a representative code or 0 is the user's choice; checking filled-in codes). They share the
     common rules (`{{ОБЩИ ПРАВИЛА}}`):
     - search the CN8 sheet with code, never invent a code;
     - rate every row *Висока*, *Средна* or *Ниска*;
     - for *Ниска*, leave the code empty and ask;
     - write the answers into the workbook with openpyxl (codes as text) and return it as "… - попълнен.xlsx".

     The user's own templates are `.md` files in the `AiTemplates` folder next to the client database.
  3. *Import from AI* (`ProductAiWorkbook.Read`/`Apply`) finds the header by its texts and matches products by
     code (also with the leading zeros Excel drops). Rows of high or medium certainty with a valid code
     (00000000 makes a service) go into the table, unsaved; so do rows without a certainty (filled in by hand).
     Low rows and codes outside the lists are not applied (`WB-AI-*`). Rows the assistant has not come to yet
     (no certainty, note or other codes, nothing changed) are counted apart. The AI column shows the certainty
     and the question until another client is chosen.
- **Quantity / unit price:** the reports have none.
  - The stored invoice lines bring them (the workbook, or *Monthly file › Invoice lines*).
  - Otherwise the client option *Quantity 1 when unknown* sets quantity 1 and price = amount.
  - Otherwise `SA-B-QTY`, and the validator's required-field errors.
- A ledger row with no amounts in the base columns is not reported as an invoice (`SA-B-INV-EMPTY`).

### 7.3 VAT ledger columns → NRA tax codes (`VatColumns`)

⚠ **These defaults are the firm's reading of the NRA ledger format and must be confirmed by the accountants (Q1).**
Column 23 is shown as "Not confirmed (Q1)" under *Mapping › Ledger columns* until the client has its own code for it.
Each client can override a column under *Mapping › Ledger columns* (stored as `sales:NN` / `purchases:NN`).

| Sales column | Role | Tax code | Rate |
|---|---|---|---|
| 9, 10 | totals | — | |
| 11 / 12 | base / VAT | 100211 | 20 % |
| 13 (ICA), 14 (art. 82(2)–(6)) / 15 | base / VAT | 100212, 100226 | 20 % |
| 16 | VAT only (personal needs) | 100223 | 20 % |
| 17 / 18 | base / VAT | 100213 | 9 % |
| 19 | base | 100214 | 0 % (chapter 3) |
| 20 | base | 100215 | 0 % (ICS) |
| 21 | base | 100216 | 0 % (art. 140, 146, 173) |
| 22 | base | 100217 | art. 21(2), another member state |
| 23 | base | 100218 ⚠ | art. 69(2), outside Bulgaria |
| 24 | base | 100219 | exempt |
| 25 | base | 100225 | 0 % (triangular, intermediary) |

| Purchase column | Role | Tax code |
|---|---|---|
| 9 | base and VAT, no tax credit | 100330 |
| 10 / 11 | base / VAT, full credit | 100331 |
| 12 / 13 | base / VAT, partial credit | 100332 |
| 14 | VAT only, annual adjustment art. 73(8) | 100242 |
| 15 | base, triangular acquisition | 100344 |

Document types by name (`VatColumns.DocType`):

| Name | Code |
|---|---|
| фактура | 01 |
| дебитно известие | 02 |
| кредитно известие | 03 |
| регистър на стоки | 04 |
| митническа декларация | 07 |
| протокол | 09 |
| фактура / дебитно / кредитно известие по касова отчетност | 11 / 12 / 13 |
| кредитно известие / протокол по чл. 126б | 23 / 29 |
| отчет за извършените продажби | 81 |
| отчет … при специален режим | 82 |
| протокол за изискуемия данък по чл. 151в, ал. 3 | 91 |
| протокол за данъчния кредит | 92 |

An unknown name gives `SA-L-TYPE` / `SA-B-INVTYPE`, and 01 is reported.

### 7.4 Payments

An article of the month becomes a payment when it has a customer or supplier line and either:

- a cash line (501/502) → method 01;
- a bank line (503/504) → method 03 (when both appear, 03, with `SA-B-PAY-MIXED`);
- or, without money lines, only party lines with both a customer and a supplier → offset, 02.

VAT closing articles are left out.

- One payment line per party line. A credit on the settlement account is money received (`D`); negative amounts
  flip the side.
- The settled invoice is the other document with the same "Партида".
- ⚠ Bank fees posted inside a payment article are not payment lines (they stay in the GL only; Q7).

## 8. Decisions (`Resolutions`, *Monthly file*)

A finding with a key can be decided. The decision is stored with the client and applied to every later build:

- **Acknowledge** (`ignore`): the finding stays visible as information, "[Прието]/[Acknowledged] …".
- **Use a value** (`value`): for `SA-B-NOVAT` the value is the **tax code of that document**. The key is
  `SA-B-TAX|S|<number without leading zeros>|yyyyMMdd`, and the code replaces the column codes of the whole
  document.

Keys name the thing, not the run (e.g. `SA-J-BAL|415-1`, `SA-B-NRA|202601`), so a decision survives a
re-import. Findings without a key (most validator findings) are fixed with data instead. All decisions are listed,
and can be deleted, under *Mapping › Decisions*.

## 9. Workbooks for the missing data (`ClientWorkbooks`)

The reports lack party addresses, product data, and invoice-line quantities and prices. Four workbooks carry
them out to Excel and back (*Mapping › Export/Import*, *Monthly file › Workbooks to fill in*,
`saft source-build --workbooks`, `saft client-import`). Common layout:

- title in row 1, the note in row 2, the header in row 5, data from row 6;
- yellow columns are edited, grey ones are for reading;
- drop-down lists come from a sheet "Списъци", and name columns are formulas (VLOOKUP) on it;
- the kind of workbook is recognised by its sheet name;
- files are named `<EIK>_accounts.xlsx`, `_parties`, `_products`, `_invoice-lines_<yyyy-MM>`.

**Whose a workbook is** (`FileStamps`, `FileOwner`). Each workbook the program writes carries a custom document
property "SAF-T Transform": `kind=…; eik=…; client=…; period=…; created=…`. The four workbooks carry the client's EIK
(the invoice lines also their month); the AI workbooks carry only a random code of the client
(`ClientOptions.FileKey`), never its name or EIK. Before an import, `FileOwner.Check` compares the stamp with the
selected client, and another client's workbook is refused (the program offers to switch to that client). A workbook
without a stamp (from an older version) is checked by the EIK its file name starts with, then by the client name in
its title, and is imported only after a confirmation. Invoice lines of a month other than the one built are imported
only after a confirmation.

| Workbook (sheet) | Columns | Import rules |
|---|---|---|
| Accounts ("Сметки") | Account · Name · NRA account · NRA name · Type · Sub-accounts · Currency · "Колич." is · Confirmed · Origin | Rows with an invalid NRA account, type, analytics or quantity meaning are not changed (`WB-ACC-*`). A changed row gets origin `import`. |
| Parties ("Контрагенти") | ID · Name · Registration · VAT · Country · City · Street · Postal code · SAF-T ID override · SAF-T ID used · Related · Program code · Currency · In the reports as · Confirmed | An empty ID adds a party. The country must be ISO 3166 (else not stored) and is derived from the VAT prefix when empty. A new or renamed party also gets a name key. |
| Products ("Продукти") | Product code · Default account · Account name · Description · Goods/Services · CN code · Unit · Group · Delete (Y) | Keyed by code (case ignored); "0" is not a product. The export suggests one row per account that needs a product: code = account, description = account name, 01 for 702/30x, else 02. |
| Invoice lines ("Редове") | Ledger (S/P) · Number · Date · Type · Party · Line · Account · Product code · Description · Quantity · Unit · Unit price · Amount · Tax code | Exported from the month's build (one row per line). Amount = quantity × price when it is empty. Each imported document replaces the stored lines of that document. Lines are renumbered when numbers are missing or repeated. A tax code missing from the nomenclature is not taken (`WB-INV-TAX`): the line keeps its other data and gets its ledger column's code. Quantity × price is compared with the amount in absolute values (`WB-INV-QxP`), so a credit note may be written as −1 × 200 = −200 or 1 × 200 = −200. |

The "Контрагенти за AI" workbook (`PartyAiWorkbook`, *Counterparty register › To fill in › Export for AI*) is not
imported here: `ClientWorkbooks.Import` refuses it and says where it belongs. It holds the parties VIES did not fill
in, natural persons left out (EGN/LNC, a sub-account of an NRA 42… account, or a name that reads as a person's with
no company number). Columns: ID · Name in the books · Role · then, for the assistant, Registration · VAT · Country ·
City · Street · Postal code · Official name · Certainty · Source · Note · Other candidates. Reading it back
(`Read`/`Apply`, `WB-AIP-*`): numbers are normalised (BG + EIK, GR → EL, the country from the VAT prefix), EIKs and
VAT numbers are checked (an EGN is never taken), and only empty fields are filled, for high or medium certainty; a
country that differs keeps the city and address, a city that differs keeps the street and postal code, and numbers
of another company change nothing. Test values count as empty.

The "Сметки за AI" workbook (`AccountAiWorkbook`, *Mapping › Accounts › Non-standard chart › 1. Export for AI*) is for
a chart that does not follow the national one. It holds the accounts the table shows (filter with *Only to check*
first), with no amounts and no client name; an IBAN in an account's name is masked. Columns: Client account · Account
name · Sub-accounts · Now: NRA account · Now: why, then, for the assistant, NRA account · Type (both filled in with the
present values) · Certainty · Note or question · Other possible accounts. The sheets "Сметкоплан на НАП" (the chart)
and "Указания" go with it. Reading it back (`WB-AIA-*`): rows of high or medium certainty with an account of the chart
are put in the table, not confirmed, with origin `ai`; rows of low certainty and accounts the chart does not have are
only shown, with the assistant's question. Nothing is stored until *Save*. Its templates are the category `accounts`
(`smetki-osnoven`, `smetki-nestandarten`). `ClientWorkbooks.Import` refuses the file and says where it belongs.

**Copying another client's mapping** (`MappingCopy`, same panel): the NRA account, type, sub-accounts, currency and
"Колич." meaning of another client's accounts, for this client's accounts of the same number (sub-accounts too). By
default only untouched rows (origin `auto`, not confirmed) change. Rows set by a person or confirmed are replaced, and
the other client's other accounts added, only when asked. Copied rows have origin `copy` and are not confirmed; a name
that differs between the two clients is pointed out.

### 9.1 Invoice lines in the program (`InvoiceLineEdits`)

*Monthly file › Invoice lines* is the program's counterpart of the invoice lines workbook. It lists the month's lines
as built: document, date, party, amount and account to read; quantity, unit, unit price, product code and
description to fill in.

- Numbers are typed with "," or "." for the decimals. A new quantity works out the unit price from the amount
  (two decimals), unless a price was typed.
- *Save the lines* stores every line of each changed document, as a workbook import does (the document's stored
  lines are replaced), and builds the month again. *Build* saves unsaved edits first.
- Account, amount and tax code stay as built, so the lines still fit the VAT ledger's columns.
- A product code or unit is stored when it was changed or was stored before; otherwise the account's default
  product (and its unit) keeps applying.
- Stored lines are found by side, number and date. A document whose number and date another document of the same
  side shares is not saved: the lines of the two could not be told apart.
- Findings: `INV-EDIT-UOM` (a unit that is not in the nomenclature is not taken) and `INV-EDIT-QxP` (quantity × price
  differs from the amount, in absolute values, by more than 0.05 and 1 %).

## 10. Issue codes

Generated from the source (`Decision` = the finding has a key and can be acknowledged or answered). The general
validator's findings (steps 1–2: `REQ`, `XSD`, `INVL-…` …) appear in the same list in the app; they have no key and
are fixed with data.

### Reading files

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `SA-FILE` | Error |  | File '…' cannot be read: … — or — File '…' is empty. |
| `SA-KIND` | Warning |  | '…' is not recognised as a report (chart of accounts, trial balance, journal or VAT ledger) and is skipped. |
| `SA-SHEETS` | Info |  | File '…' has several sheets with data — only the first one ('…') is read. |

### Chart of accounts (`SA-CH-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `SA-CH-DEF` | Warning |  | Account …: unknown type '…' (А/П, А or П expected). |
| `SA-CH-DUP` | Warning | yes | Sub-account …/… is listed more than once. — or — Account … is listed more than once. |
| `SA-CH-EIK` | Warning |  | The chart of accounts contains several EIKs: …. — or — EIK '…' in the chart of accounts is invalid. |
| `SA-CH-EMPTY` | Error |  | The individual chart of accounts has no accounts. |
| `SA-CH-HEAD` | Error |  | Chart of accounts: the header row (EIK, Сметка, Име на сметка, Код подсм., Име на подсметка) was not found. — or — Individual chart of accounts: the header row (Сметка, Наименование, Деф., Вид …) was not found. |
| `SA-CH-NAME` | Warning |  | Account … has different names: '…' and '…'. |
| `SA-CH-ROW` | Warning |  | A row without an account number is skipped. — or — Account … has no name. |
| `SA-CH-SAMENAME` | Info | yes | Account …: sub-accounts … have the same name '…' — possibly the same party. |
| `SA-CH-TRUNC` | Info |  | … sub-account names are exactly … characters long — the program probably cuts them (the full names come from the journal and the trial balance): … |

### Trial balance (`SA-TB-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `SA-TB-ARITH` | Error |  | Account … opening … + Dt … − Kt … ≠ closing … (difference …). |
| `SA-TB-BAL` | Error |  | The opening balances do not balance: Dt … ≠ Kt …. — or — The turnovers do not balance: Dt … ≠ Kt …. — or — The closing balances do not balance: Dt … ≠ Kt …. |
| `SA-TB-DUP` | Warning |  | Account … has several rows in the trial balance. |
| `SA-TB-EMPTY` | Error |  | The trial balance has no account rows. |
| `SA-TB-HEAD` | Error |  | Trial balance: no account rows found (a column with the analytic path '\\…' is expected). |
| `SA-TB-LEVEL2` | Info |  | Account …: a second-level sub-account — the code is kept as …. |
| `SA-TB-NET` | Info |  | Accounts …: the account row shows the net balance, while the sub-accounts keep debit and credit balances apart. In SAF-T the account balance is the net one; the balances per party come from the sub-accounts. |
| `SA-TB-NOTOTAL` | Info |  | The trial balance has no total row — the grand totals were not checked. |
| `SA-TB-NUM` | Error |  | Account …: a value that is not a number in the balance and turnover columns. |
| `SA-TB-PERIOD` | Warning |  | Trial balance: the period ('за период от … до …') was not found. |
| `SA-TB-ROW` | Warning |  | A row that is not an account, a sub-account or the total is skipped. |
| `SA-TB-SUB` | Warning |  | Account …: the sub-account code does not match the analytic path . |
| `SA-TB-SUM` | Error |  | Account …: the sub-accounts add up to (open. …, Dt …, Kt …, clos. …), not to the account row (open. …, Dt …, Kt …, clos. …). |
| `SA-TB-TOTAL` | Error |  | Total row: … ≠ the sum of the accounts …. |

### Journal (`SA-J-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `SA-J-ACC` | Error | yes | Document …: a … amount of … without an account. |
| `SA-J-BAL` | Error | yes | Article … (… ) does not balance: Dt … ≠ Kt …. |
| `SA-J-DATE` | Error | yes | Document …: the posting date '…' cannot be read. — or — … more rows with an unreadable posting date. |
| `SA-J-DOCDATE` | Warning | yes | Document …: the document date '…' cannot be read. |
| `SA-J-DOCDUP` | Warning | yes | … no. … of … appears under several IDs: …. Check that it is not posted twice. |
| `SA-J-EMPTY` | Error |  | The journal has no rows. |
| `SA-J-EXTRA` | Warning / Info |  | Journal: unknown columns that are not used: … |
| `SA-J-HEAD` | Error |  | Journal: the header row (ID, СС, Папка …) was not found. — or — Journal: columns … are missing. |
| `SA-J-LATE` | Info |  | … documents were posted more than 3 months after their date: … |
| `SA-J-MANGLED` | Info |  | … rows: the party ID was saved as a number and lost its last digits (e.g. …). It is the program's placeholder for parties without an EIK/VAT number; the party is recognised by its sub-account instead. Affected: … |
| `SA-J-NEG` | Info |  | … lines with a negative amount (red reversals, credit notes, offsets) — they keep their sign: … |
| `SA-J-NOAMOUNT` | Warning |  | Document …: account … without an amount — 0 is used. |
| `SA-J-NUMID` | Warning / Info | yes | ID '…' (… rows…): …. Check the party's EIK/EGN. |
| `SA-J-NUMYEAR` | Warning | yes | Document … : the number '…' contains the year … but it was posted in … — probably a typing error. |
| `SA-J-ROW` | Warning |  | A row without ID or СС is skipped. |
| `SA-J-SPLIT` | Warning | yes | Article …-…: its rows are not next to each other in the journal. |
| `SA-J-ZERO` | Info |  | … lines with a zero amount (left out of the general ledger): … |

### VAT ledgers (`SA-L-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `SA-L-COLS` | Warning / Info |  | …: columns … are missing. — or — …: unknown columns … — not used. |
| `SA-L-DATE` | Warning |  | …: the date '…' cannot be read. |
| `SA-L-DUP` | Error | yes | … is entered more than once. |
| `SA-L-EMPTY` | Info |  | …: no documents for the period. |
| `SA-L-HEAD` | Error |  | …: the row with the column numbers (1, 2, 3 …) was not found. |
| `SA-L-NONUM` | Error |  | …: a document without a number. |
| `SA-L-NOTOTAL` | Warning |  | …: no totals row ('Суми дневник') — the totals were not checked. |
| `SA-L-NOVAT` | Warning | yes | … — a tax base of … in column … without tax in column …. Check that the document is in the right column (e.g. an exempt supply). |
| `SA-L-NUM` | Error |  | …: column … is not a number. |
| `SA-L-OTHER` | Info |  | … — column … holds '…'; its meaning is unknown and it is not used. |
| `SA-L-OUTSIDE` | Info |  | … documents are dated outside the tax period …/… |
| `SA-L-PARTY` | Warning | yes | … — the party ID is missing. — or — … — VAT number '…' is invalid (check digit). — or — … — ID '…' is not a valid EIK or EGN. |
| `SA-L-PERIOD` | Warning |  | …: the tax period (e.g. '1`2026г.') was not found. |
| `SA-L-PSEUDO` | Info |  | … documents have a party without an EIK/VAT number (placeholder … ): …. The SAF-T ID is set under 'Mapping' › 'Parties'. |
| `SA-L-RATE` | Warning | yes | … — tax … does not match base … × …. |
| `SA-L-ROW` | Warning |  | …: a row without a sequence number is skipped. |
| `SA-L-SUM10` | Warning | yes | … — column 10 ≠ columns 12+15+16+18 . |
| `SA-L-SUM9` | Warning | yes | … — column 9 ≠ columns 11+13+14+17+19+20+21 . |
| `SA-L-TOTAL` | Error |  | …, column …: the documents add up to …, the totals row says …. |
| `SA-L-TYPE` | Warning |  | …: unknown document type: …. |
| `SA-L-VATONLY` | Warning | yes | … — tax in column … without a tax base in column …. |
| `SA-L-ZERO` | Warning | yes | … — all amounts are 0. |

### Between the reports (`SA-X-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `SA-X-4536` | Info |  | … documents in … carry VAT on account 4536 (deferred tax credit) and are not in the purchase ledger for the period: … |
| `SA-X-CHART` | Warning | yes | Account … is used but missing from the chart '…'. |
| `SA-X-CHIND` | Info |  | … accounts with data are missing from the individual chart (type, analytics): …. Their type is taken from the NRA chart. |
| `SA-X-CHSUB` | Warning |  | … sub-accounts are used but missing from the chart of accounts: …. The chart is probably older than the data. |
| `SA-X-COMPANY` | Error |  | The reports belong to different companies: …. Import one client's reports together. |
| `SA-X-IBAN` | Warning | yes | Account … '…': IBAN … fails the check (check digits) and is not taken. Correct the name in the accounting program or enter the right IBAN under 'Clients' › 'Bank accounts'. |
| `SA-X-JDUP` | Warning |  | Article … is in more than one journal — it is taken once. |
| `SA-X-JL` | Warning | yes | … no. … of … was posted in … but is not in the … for the period. |
| `SA-X-LJ` | Warning | yes | … no. … of … is not in the journal — it will have no general ledger entry. |
| `SA-X-LJ-OK` | Info |  | …: all … documents were found in the journal. |
| `SA-X-NOCHART` | Info |  | No chart of accounts — the account names come from the trial balance and the journal. |
| `SA-X-SAMENAME` | Info | yes | '…' is on several sub-accounts of account … In SAF-T they become one party when they are merged under 'Mapping' › 'Parties'. |
| `SA-X-SUBNAME` | Warning | yes | Sub-account … has different names: …. |
| `SA-X-TBJ` | Error | yes | Account …: the trial balance turnover (Dt …, Kt …) does not match the journal for … – … (Dt …, Kt …). — or — Sub-account …: the trial balance turnover (Dt …, Kt …) does not match the journal (Dt …, Kt …). — or — … more differences between the trial balance and the journal. |
| `SA-X-TBJ-OK` | Info |  | The turnover of all … accounts and … sub-accounts matches the journal for … – …. |
| `SA-X-TBNOJ` | Info |  | The journal has no postings in the trial balance period (… – …) — the turnovers were not compared. |
| `SA-X-TBPART` | Warning |  | The journal starts on …, after the start of the trial balance — if the journal export does not cover the whole period, that explains the turnover differences. |
| `SA-X-TWICE` | Warning |  | The chart of accounts was imported more than once — the first file is used. |
| `SA-X-VAT` | Warning | yes | … VAT in the ledger … (columns …) ≠ the turnover of account … in the journal … (VAT closing left out). |
| `SA-X-VAT-OK` | Info |  | … the ledger VAT matches the turnover of account …. |

### Monthly file (`SA-B-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `SA-B-ACC-AUTO` | Warning |  | … accounts are not stored for the client and were mapped automatically: …. Import the reports under 'Import reports' so they are stored and can be reviewed. |
| `SA-B-ACC-CLASS` | Warning | yes | Account … is in class …, but its NRA account … is in class … . Check the NRA account under 'Mapping' › 'Accounts'; if it is right, acknowledge the finding. |
| `SA-B-ACC-CONF` | Info |  | … accounts use a suggestion that is not confirmed yet: …. |
| `SA-B-ACC-PARTY` | Warning | yes | The sub-accounts of … are reported as …, but …. Check the NRA account and the 'Sub-accounts' column under 'Mapping' › 'Accounts'; if it is right, acknowledge the finding. |
| `SA-B-ACC-SIDE` | Warning | yes | Account … is …, but its … balance is … . If its balance can be either, its type is 'Bifunctional' — change it under 'Mapping' › 'Accounts'; otherwise check the NRA account or acknowledge the finding. |
| `SA-B-CLIENT` | Warning | yes | The reports belong to '…', but the selected client is '…'. |
| `SA-B-CURRENCY` | Warning |  | Accounts where 'Колич.' is a currency amount but no currency is set: …. Set the currency under 'Mapping' › 'Accounts'. |
| `SA-B-EIK` | Error | yes | The chart of accounts belongs to EIK …, but the client's EIK is … — are the reports of another company? |
| `SA-B-HDR` | Warning |  | The data of client '…' is incomplete (address, bank account or 'part of a group') — fill it in under 'Clients'. |
| `SA-B-IBAN` | Warning | yes | IBAN … (account … '…') is not one of the company's bank accounts. If the account is open, add it under 'Clients' › 'Bank accounts'; if it is closed, acknowledge this finding. |
| `SA-B-INV-COLS` | Info |  | … documents of the …: the lines follow the ledger columns, because the article has no base lines or their amounts differ from the ledger (ledger ≠ article): …. |
| `SA-B-INV-EMPTY` | Info |  | … no. … of …: no amounts in the tax base columns — not reported as an invoice. |
| `SA-B-INV-IMPCODE` | Warning | yes | … documents of the …: an imported line has a tax code the document does not have in the ledger — the ledger's code is used (workbook → ledger): …. If the ledger is right, correct the code in the invoice lines workbook. |
| `SA-B-INV-IMPSUM` | Warning | yes | … documents of the …: the imported lines do not add up to the base in the ledger (lines ≠ ledger): …. Correct the lines in the invoice lines workbook and import it again. |
| `SA-B-INV-IMPTAX` | Warning | yes | … documents of the …: the imported lines cannot be placed on the document's ledger columns (a line without a column or a column without lines), so they are not used — the lines follow the journal or the ledger columns: …. Give each line the tax code of one of the document's columns and import the workbook again. |
| `SA-B-INV-MONTH` | Warning | yes | … documents of the … were posted in another month, so their entry is not in this file: …. |
| `SA-B-INV-NOGL` | Error | yes | … documents of the … have no journal article — every invoice must point to a general ledger entry: …. |
| `SA-B-INV-PARTY` | Warning |  | … parties of the VAT ledgers are not stored for the client: …. |
| `SA-B-INVTYPE` | Warning | yes | The type of document '…' no. … was not recognised — 01 (invoice) is reported. |
| `SA-B-NOCODE` | Error | yes | Column … of the … has no tax code — set it under 'Mapping' › 'Ledger columns'. |
| `SA-B-NOJ` | Error |  | The journal has no postings in … |
| `SA-B-NOLEDGER` | Warning | yes | There is no … for … — the … invoices will not be reported. Import the ledger. |
| `SA-B-NOTB` | Warning | yes | There is no trial balance up to the start of … — the opening balances are the sum of the journal postings from …. That is right only if the journal starts with the opening entries. Import a trial balance. |
| `SA-B-NOVAT` | Warning | yes | … no. … : base … in column … (code …) but no VAT in column …. Choose the right tax code as the decision on this finding. |
| `SA-B-NRA` | Error | yes | … accounts have no NRA account: …. Set it under 'Mapping' › 'Accounts'. |
| `SA-B-PARTY-ADDR` | Warning |  | … parties have no city or country (required in SAF-T): …. Fill them in under 'Counterparty register' — once for all clients — or under 'Mapping' › 'Parties'. |
| `SA-B-PARTY-INT` | Info |  | … parties have no EIK, EGN or VAT number and are reported with an internal code (15…/14…): …. |
| `SA-B-PARTY-LINK` | Warning |  | … customer/supplier sub-accounts are not linked to a party: …. Import the reports again ('Import reports') — the import creates the missing parties. |
| `SA-B-PARTY-REG` | Info |  | … parties took their address from the counterparty register (by EIK, VAT or registration number): …. |
| `SA-B-PAY-MIXED` | Info |  | … articles have both cash and bank lines — reported as non-cash payments (03): …. |
| `SA-B-PRODUCT` | Warning | yes | Invoice lines without a product, by account: …. Set a product for the account under 'Mapping' › 'Products'. |
| `SA-B-PRODUCT-CODE` | Warning | yes | Product codes of the imported invoice lines that are not in the client's products: …. Add them under 'Mapping' › 'Products' or with the products workbook (description, type, unit, CN code). |
| `SA-B-PROTOCOL` | Info | yes | … documents of the … have only VAT postings (protocols, customs declarations): the invoice account is the party's settlement account, the line account comes from the party's invoice with the same base or the account it uses most. Please review: …. |
| `SA-B-QTY` | Warning | yes | … invoice lines have no quantity and unit price (the reports do not contain them). Fill them in under 'Monthly file' › 'Invoice lines' (or with the invoice lines workbook), or turn on 'Quantity 1 when unknown' under 'Clients' › 'Settings'. |
| `SA-B-TB` | Info |  | The balances come from the trial balance '…' for … |
| `SA-B-TBDIFF` | Warning | yes | For … accounts the opening balance + the journal turnover does not give the closing balance of the trial balance: …. |
| `SA-B-TBJ` | Info |  | The opening balances are the trial balance '…' as of … plus the journal postings until …. |
| `SA-B-TEST` | Warning |  | … parties have a test country or city (the red TEST buttons): …. The file is for trying out only — replace them with the real ones or remove them under 'Counterparty register'. |
| `SA-B-ZERO` | Info |  | … lines with a zero amount are left out…. |
| `SA-B-ZERO-KEPT` | Info |  | … articles have only zero amounts but are reported, because a VAT ledger document points to them. |

### Workbook import (`WB-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `WB-ACC-AN` | Error |  | Account …: '…' — allowed are … or empty. |
| `WB-ACC-CUR` | Warning |  | Account …: currency '…' is not in the nomenclature. |
| `WB-ACC-NRA` | Error |  | Account …: '…' is not an NRA account — the row was not changed. |
| `WB-ACC-QTY` | Error |  | Account …: '…' — allowed are currency, quantity or empty. |
| `WB-ACC-TYPE` | Error |  | Account …: type '…' — allowed are Active, Passive, Bifunctional. |
| `WB-AI-CERT` | Warning |  | Product …: certainty '…' is not 'Висока', 'Средна' or 'Ниска' — taken as low. |
| `WB-AI-CN` | Error |  | Product …: CN code '…' — 8 digits, 00000000 for services or 0; not applied. |
| `WB-AI-CNNOM` | Warning |  | Product …: CN code '…' is not in the CN8 nomenclature — not applied. |
| `WB-AI-CODE` | Error |  | Row without a product code — skipped. |
| `WB-AI-DUP` | Error |  | Product … is repeated — the first row is used. |
| `WB-AI-GS` | Warning |  | Product …: kind '…' — 01 (goods) or 02 (services); ignored. |
| `WB-AI-LOW` | Warning |  | Product …: low certainty — not applied, you decide.… |
| `WB-AI-SHEET` | Error |  | '…' has no sheet with the columns 'Код на продукта' and 'Сигурност' — it is not the 'Продукти за AI' workbook exported by the program. |
| `WB-AI-UOM` | Warning |  | Product …: unit '…' is not in the NRA's list — not applied. |
| `WB-AIA-CERT` | Warning |  | Account …: certainty '…' is not 'Висока', 'Средна' or 'Ниска' — taken as low. |
| `WB-AIA-CODE` | Error |  | Row without the client's account — skipped. |
| `WB-AIA-DUP` | Error |  | Account … is repeated — the first row is used. |
| `WB-AIA-LOW` | Warning |  | Account …: low certainty — not applied, you decide.… |
| `WB-AIA-NRA` | Warning |  | Account …: '…' is not in the NRA chart — not applied. |
| `WB-AIA-SHEET` | Error |  | '…' has no sheet with the columns 'Сметка на клиента' and 'Сигурност' — it is not the 'Сметки за AI' workbook exported by the program. |
| `WB-AIA-TYPE` | Warning |  | Account …: type '…' — 'Активна', 'Пасивна' or 'Активно-пасивна'; ignored. |
| `WB-AIP-CERT` | Warning |  | …: certainty '…' is not 'Висока', 'Средна' or 'Ниска' — taken as low. |
| `WB-AIP-COUNTRY` | Warning |  | …: country '…' is not an ISO 3166 code (BG, DE, IE …) — ignored. |
| `WB-AIP-CTRYVAT` | Info |  | …: the country is …, but the VAT number is from … — check it (possible when the company is VAT-registered in another country too). |
| `WB-AIP-DIFF` | Warning |  | … — the AI proposes '…', the program has '…'; not changed. |
| `WB-AIP-DUP` | Error |  | ID … is repeated — the first row is used. |
| `WB-AIP-EIK` | Warning |  | …: EIK '…' — 9 or 13 digits with a valid check digit; ignored. |
| `WB-AIP-EIKVAT` | Warning |  | …: EIK '…' and VAT number '…' do not match — ignored. |
| `WB-AIP-ID` | Error |  | Row without the party's ID — skipped. — or — ID '…' is not a party's ID — the row was skipped. |
| `WB-AIP-LOW` | Warning |  | …: low certainty — not applied, you decide.… |
| `WB-AIP-NAME` | Info |  | …: the workbook names it '…' — the row was applied by ID …. |
| `WB-AIP-OTHER` | Warning |  | …: the AI names another company, while the program has … — nothing was applied; check it. |
| `WB-AIP-PERSON` | Warning |  | …: VAT number '…' is a natural person's (EGN/LNC) — ignored. — or — …: '…' is a natural person's EGN or LNC — ignored. |
| `WB-AIP-POSTAL` | Warning |  | …: postal code '…' — in Bulgaria it has 4 digits; ignored. |
| `WB-AIP-SHEET` | Error |  | '…' has no sheet with the columns '№', 'Име в счетоводството' and 'Сигурност' — it is not the 'Контрагенти за AI' workbook exported by the program. |
| `WB-AIP-VAT` | Warning |  | …: VAT number '…' — the country prefix and the number (BG + EIK, DE123456789 …); ignored. |
| `WB-INV-AMOUNT` | Error |  | No. …: the line has no amount (nor quantity × price) — skipped. |
| `WB-INV-DOC` | Error |  | Row without ledger (S/P), document number or date — skipped. |
| `WB-INV-QxP` | Warning |  | No. …, line …: quantity × price = …, but the amount is …. |
| `WB-INV-TAX` | Error |  | No. …: tax code '…' is not in the nomenclature — not taken; the line gets the code of its ledger column. |
| `WB-INV-UOM` | Warning |  | No. …: unit '…' is not in the nomenclature. |
| `WB-PRD-ACC` | Warning |  | Product …: account '…' is not one of the client's accounts. |
| `WB-PRD-ACCDUP` | Warning |  | Account … is the default of several products — … is used. |
| `WB-PRD-CN` | Warning |  | Product …: CN code '…' is not in the nomenclature. |
| `WB-PRD-CODE` | Error |  | Row without a product code — skipped. |
| `WB-PRD-DUP` | Error |  | Code '…' is repeated — the first row is used. |
| `WB-PRD-GS` | Error |  | Product …: '…' — 01 (goods) or 02 (services). |
| `WB-PRD-REQ` | Warning |  | Product …: no description, type (01/02) or unit — required in SAF-T. |
| `WB-PRD-UOM` | Warning |  | Product …: unit '…' is not in the nomenclature. |
| `WB-PRD-ZERO` | Warning |  | Code '0' is not a product — leave the account without one; the program uses '0' where it is allowed. |
| `WB-PTY-ADDR` | Warning |  | …: no city or country — required in SAF-T. |
| `WB-PTY-COUNTRY` | Error |  | …: country '…' is not an ISO 3166 code (e.g. BG, RO, DE) — it was not stored. |
| `WB-PTY-ID` | Error |  | ID … is not a party of this client — the row was skipped. |
| `WB-PTY-NAME` | Error |  | Row without a name — skipped. |
| `WB-PTY-REG` | Warning |  | …: '…' is not a valid EIK or EGN. |
| `WB-PTY-SAFTID` | Error |  | …: SAF-T ID '…' — … |

### Invoice lines saved in the program (`INV-EDIT-`)

| Code | Severity | Decision | Message (EN) |
|---|---|---|---|
| `INV-EDIT-QxP` | Warning |  | No. …, line …: quantity × price = …, but the amount is …. |
| `INV-EDIT-UOM` | Error |  | No. …, line …: unit '…' is not in the nomenclature — not taken. |

<!-- 183 codes -->

### Not confirmed (`SA-Q…`)

Raised by `Assembler.OpenQuestionFindings` from `OpenQuestions` (so not in the generated tables above). Each is a
Warning with a decision: the key is the code itself, so acknowledging it holds for the client in every month.

| Code | Raised when the monthly file … |
|---|---|
| `SA-Q1` | has a sales document in column 23 with the default code (no client code for the column, no decision) |
| `SA-Q2` | has protocols (documents with only VAT postings) |
| `SA-Q3` | gave quantity 1 to invoice lines (client option *Quantity 1 when unknown*) |
| `SA-Q4` | reports parties with an internal ID (14…/15…) |
| `SA-Q5` | uses accounts of 601, 602, 606 or 609 whose mapping is not confirmed |
| `SA-Q6` | took a foreign-currency amount from "Колич." on an account whose mapping is not confirmed |
| `SA-Q7` | has payment articles with expense lines (class 6) |
| `SA-Q8` | has articles with VAT on 4536 |
| `SA-Q9` | uses account 489 without a confirmed mapping |

## 11. Open questions for the accountants

They are asked in [For_Confirmation.md](../For_Confirmation.md), with what the program does until they are answered.
`OpenQuestions` (Core) lists the same numbers. A monthly file that relies on one of these rules gets the warning
`SA-Q<n>`, naming what the rule decided (section 10).

| No. | Question | Flag in the app |
|---|---|---|
| Q1 | Sales column 23 → 100218? And the other column codes (section 7.3) | `SA-Q1`; *Mapping › Ledger columns* |
| Q2 | Protocols: which accounts; protocols without VAT (section 7.2) | `SA-Q2` |
| Q3 | Quantities and unit prices; is "quantity 1, price = amount" acceptable? | `SA-Q3`; the option under *Clients* |
| Q4 | Parties without an ID (the 999… placeholder): which SAF-T ID? | `SA-Q4` |
| Q5 | 601/602/606/609 sub-accounts: "split + name keywords" (section 6.1) | `SA-Q5` |
| Q6 | Currency accounts: is "Колич." always the foreign-currency amount? (section 6.3) | `SA-Q6` |
| Q7 | Bank fees inside payment articles (section 7.4) | `SA-Q7` |
| Q8 | Deferred VAT on 4536 | `SA-Q8` |
| Q9 | Account 489 (not in the NRA chart) | `SA-Q9` |
| Q10 | The program's name and the final export set | — |
| Q11 | The company's bank accounts: which are open, the right IBANs | `SA-X-IBAN`, `SA-B-IBAN` |
| Q12 | Tax types 600/700 on general ledger lines (now 000 everywhere) | — |

When a question is answered:
1. change or keep the rule in the code;
2. remove the question from `OpenQuestions` (for Q1, also from `UnconfirmedColumns`);
3. update the section above that describes the rule, and the answer in For_Confirmation.md.

## 12. When an export changes

| Change | Where to adjust |
|---|---|
| A report is not recognised | `ReportReader.Detect` (titles / header keys) |
| A column was renamed or moved | the parser's header lookup (`FindColumn`, `Col`, the `Known` list in `JournalParser`) |
| A new ledger column or a changed meaning | `VatColumns.DefaultSales` / `DefaultPurchases` (or a client override) |
| A new document type name | `VatColumns.DocTypes`; journal codes in `DocTypeFromJournalCode` |
| A new placeholder ID form | `JournalParser.PartyIdOf`, `VatLedgerParser.PseudoIdPrefix`, `MappingSuggester.ReadId` |
| Sub-account names no longer cut | `ChartParser.ListNameLength` |
| Different customer / supplier accounts | client options (Clients page) or the Accounts table |

Every change should come with a synthetic case in `SoftwareADemo.cs` and a test in `tests/SaftTransform.Tests`.

## 13. The client's files (`ClientFiles`, *Client files* page)

The program keeps its own copy of each client's files, so that a client's months stay apart and a corrected export
can be swapped in and compared. The folder for all clients is *Settings › Folder for the clients' files*; by default
it is `Клиенти` next to the `Data` folder. Each client has one folder, named once as `<name> (<EIK>)` and kept in the
client's options (renaming the client does not move it):

```
Клиенти\Демо Търговия ЕООД (999000009)\
  2026-01\Отчети\                         the reports the month was last built from
  2026-01\XML\                            the XML files saved for the month
  2026-01\Файлове\                        the month's invoice-lines workbook
  2026-01\Заменени\<yyyyMMdd-HHmmss>\…    the versions replaced
  Файлове\                                the client's other workbooks (accounts, parties, products, AI workbooks)
```

Each folder lists its files in `files.json`: name, kind, period, SHA-256, size, where the file was copied from, when
it was added and when it was replaced.

| When | What is kept |
|---|---|
| A month is built (*Monthly file*) | `SourceWorkflow.FilesForMonth`: the charts, the month's trial balance and the one its opening balances come from, the journals with postings in the month, the month's ledgers. The same content is kept once. A report the build no longer uses moves to `Заменени`, and the program says which (*Other reports for the month*). A file changed on disk since it was read is left for the next build. |
| The XML file is saved | in `XML`; a newer file moves the older one to `Заменени` |
| Workbooks are exported or read back | by their stamp: the invoice lines in their month's `Файлове`, the others in the client's `Файлове`; a newer one of the same kind replaces the older one |

On the page:

- *Compare* shows what changed between two versions. `ReportCompare` covers accounts, trial-balance amounts,
  journal articles, and ledger documents and totals. `XmlCompare` covers the company, the period, accounts and
  balances, customers, suppliers, products, transactions, invoices and payments.
- *Compare files…* does the same for two files from the disk (an XML file made elsewhere, say).
- *Replace…* takes a corrected export of a kept report. It must be of the same kind and the client's (by the EIK,
  else by the names the reports print). It must also be for the same period: the ledger's month, the trial
  balance's period, or postings in the month for a journal. What changes is shown before the old file moves to
  `Заменени`.
- *Build the month again* reads the kept reports like a new export and builds the month from them. The client's
  export folder stays the one it was.
