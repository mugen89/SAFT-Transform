# SAF-T Transform (BG)

Програма за стандартния одитен файл за данъчни цели (SAF-T) към НАП: Excel шаблони, проверка, XML по схема 1.0.3 и подпис с КЕП.
A desktop tool for the Bulgarian NRA SAF-T file: Excel templates, validation, XML to schema 1.0.3 and a qualified electronic signature.

**Изтегляне / Download:** [Releases](https://github.com/mugen89/SAFT-Transform/releases/latest)

> Независим инструмент, не е продукт на НАП. Сверявайте с актуалните публикации на НАП.
> An independent tool, not an NRA product. Check it against the NRA's current publications.

## Български

### Как се работи
1. Изтеглете `SaftTransform-<версия>-win-x64.zip` от Releases, разархивирайте го и стартирайте `SaftTransform.exe`. Нужен е Windows 10 или 11 (64-битов); инсталация не се изисква.
2. „Excel шаблони“ → изберете вида файл (месечен M, при поискване D, годишен A) → „Създай шаблон“. „Създай пример“ дава попълнен образец за измислената фирма „Демо Търговия ЕООД“.
3. Попълнете листовете, по един ред на запис. Цветът на заглавието показва дали полето е задължително, а коментарът му обяснява полето.
4. „Импорт и проверка“ → заредете файла. Всяка грешка сочи листа и клетката.
5. „XML и подпис“ → създайте XML файла с името, което изисква НАП, и го подпишете с КЕП (смарт карта, токен или PFX файл).
6. Изпробвайте файла в тестовата е-услуга на НАП, преди да го подадете.

Страницата „Ръководство“ в програмата обяснява кой какво подава и кога, как се свързват секциите на файла, всички проверки, подписа и подаването.

### Отчети от счетоводната програма (тестова версия)
1. „Счетоводен софтуер А“ › „Импорт на отчети“ → изберете папката с отчетите. Отчетите са сметкоплан, оборотна ведомост, хронология и дневниците по ДДС. Програмата ги проверява един спрямо друг и създава клиента по ЕИК.
2. „Клиенти“ → попълнете данните за фирмата, които отчетите нямат.
3. „Съпоставяне“ → прегледайте сметките, контрагентите, продуктите и колоните на дневниците.
4. „Месечен файл“ → „Създай“.
   - Двоен клик върху бележка отваря мястото, където се поправя. Бележка без такова място се отваря за преглед: с редовете от отчета, за които е, и решението по нея.
   - Липсващото се допълва в програмата или чрез „Файлове за попълване“ (Excel).
   - Всяка бележка може да се приеме в прегледа ѝ, а някои — да получат стойност. Решенията се пазят при клиента.
5. Запишете XML и го подпишете.

Данните на клиентите са в папка `Data` до програмата. Ако там не може да се пише, те са в `%LOCALAPPDATA%\SaftTransform\Data`. Копирайте папката заедно с програмата.

Работни документи:
- [въпроси за потвърждение](docs/For_Confirmation.md) — програмата отбелязва зависещите от тях файлове с `SA-Q…`;
- [какво липсва в отчетите](docs/Missing_Information.md);
- [бележки за парсерите](docs/parsers/software-a.md).

### Обновления
От версия 1.1.0-beta.2 програмата се обновява сама:
- при стартиране проверява в GitHub за нова версия и пита дали да я инсталира (изключва се от „Настройки“ → „Обновления“);
- „Инсталирай и рестартирай“ изтегля новата версия, проверява контролната ѝ сума (SHA-256) и версията ѝ и рестартира програмата с нея;
- заменя се само `SaftTransform.exe`: папката `Data` с клиентите и настройките остават;
- „Тестови версии“ предлага и предварителните версии (beta). В тестовата версия е включено.

Ако програмата е в папка, в която не може да се пише (например Program Files), изтеглете новата версия от Releases. Версия 1.1.0-beta.1 не се обновява сама: заменете `SaftTransform.exe` веднъж ръчно, в същата папка, за да остане папката `Data` до него.

### Какво се проверява
Задължителните полета и форматите, кодовете от номенклатурите на НАП, контролните цифри на ЕИК, ЕГН, ДДС номер и IBAN, равенството дебит = кредит, сверката на салдата, връзките между секциите, броевете и сумите и XSD схемата. Грешките спират създаването на XML; предупрежденията изискват преглед.

### Етапи
1. Excel шаблони, XML и подпис: готово.
2. Проверка преди създаването на файла: готово.
3. Прехвърляне на данни от счетоводния софтуер (парсери, база с клиентите, решения по бележките): тестова версия 1.1. Чака отговорите на [въпросите за потвърждение](docs/For_Confirmation.md).

## English

### How it works
1. Download `SaftTransform-<version>-win-x64.zip` from Releases, unzip it and run `SaftTransform.exe`. It needs Windows 10 or 11 (64-bit); nothing is installed.
2. "Excel templates" → choose the file type (monthly M, on demand D, annual A) → "Create template". "Create example" gives a filled model for the fictional company "Демо Търговия ЕООД".
3. Fill in the sheets, one row per record. The header colour shows whether a field is required, and its comment explains the field.
4. "Import & validate" → load the file. Each error points to the sheet and cell.
5. "XML & signature" → create the XML under the file name the NRA requires and sign it with a QES (smart card, token or PFX file).
6. Try the file in the NRA test e-service before filing it.

The "Guide" page in the application explains who files what and when, how the sections of the file connect, every check, signing and filing.

### Reports from the accounting software (test version)
1. "Accounting software A" › "Import reports" → choose the folder with the reports. They are the chart of accounts, trial balance, journal and VAT ledgers. The program checks them against each other and creates the client from its EIK.
2. "Clients" → fill in the company details the reports lack.
3. "Mapping" → review the accounts, parties, products and ledger columns.
4. "Monthly file" → "Build".
   - A double click on a finding opens the place where it is fixed. A finding with no such place opens for review: with the report rows it is about and the decision on it.
   - Missing data is completed in the program or through "Workbooks to fill in" (Excel).
   - Any finding can be acknowledged in its review, and some can be given a value. Decisions are stored with the client.
5. Save the XML and sign it.

Client data is kept in a `Data` folder next to the program. If that folder cannot be written to, it is kept in `%LOCALAPPDATA%\SaftTransform\Data`. Copy the folder together with the program.

Working documents:
- [questions for confirmation](docs/For_Confirmation.md) — the program flags the files that depend on them with `SA-Q…`;
- [what the reports lack](docs/Missing_Information.md);
- [parser notes](docs/parsers/software-a.md).

### Updates
From version 1.1.0-beta.2 the program updates itself:
- at start it checks GitHub for a new version and asks whether to install it (turn this off in "Settings" → "Updates");
- "Install and restart" downloads the new version, checks its checksum (SHA-256) and its version, and restarts the program with it;
- only `SaftTransform.exe` is replaced: the `Data` folder with the clients, and the settings, stay;
- "Test versions" also offers the pre-releases (beta). It is on in a test version.

If the program is in a folder that cannot be written to (for example Program Files), download the new version from Releases. Version 1.1.0-beta.1 does not update itself: replace `SaftTransform.exe` once by hand, in the same folder, so that the `Data` folder stays next to it.

### For developers
| Folder | Contents |
|---|---|
| `src/SaftTransform.Core` | Data model, Excel templates (ClosedXML), import and export, validation, XML writer, XSD check, CAdES signing. Embeds XSD 1.0.3 and the NRA nomenclatures. |
| `src/SaftTransform.Core/Sources/SoftwareA` | Parsers, cross-checks and the monthly-file assembler for the accounting software's exports; `OpenQuestions` lists the rules awaiting confirmation. |
| `src/SaftTransform.Core/Storage` | The client database (SQLite) and the Excel workbooks for the data the reports lack. |
| `src/SaftTransform.Core/Updates` | The updater: the newest GitHub release, the download with its SHA-256 check and the replacement of the program file. It relies on the release file name `SaftTransform-<version>-win-x64.zip`. |
| `src/SaftTransform.App` | WPF desktop application (.NET 8, WPF-UI), Bulgarian and English, light and dark. |
| `src/SaftTransform.Cli` | The `saft` command line. |
| `tests/SaftTransform.Tests` | xUnit tests. |
| `docs/SAF-T-Guide.html` | The bilingual guide embedded in the application. |
| `docs/parsers/software-a.md` | Parser notes: report layouts and quirks, the monthly file, every issue code, what to change when an export changes. |
| `docs/For_Confirmation.md`, `docs/Missing_Information.md`, `docs/requirements.md` | Working documents for the accountants. |
| `tools/guide_checks.py` | Regenerates the guide's list of checks from the validator source. |
| `Official Files/` | NRA schema, Appendix 1 samples and the Appendix 2 structure definition. |

```
dotnet build
dotnet test
python -X utf8 tools/guide_checks.py          # after changing validation messages
SaftTransform.exe --screenshots <folder>      # renders every page (BG/EN, light/dark) to PNG
SaftTransform.exe --update                    # installs a newer release without asking (published program only)

# release build: one self-contained .exe
dotnet publish src/SaftTransform.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
```

Command line:
```
saft template <M|D|A> <out.xlsx>                     empty Excel template
saft example  <M|D|A> <out.xlsx> [--xml <out.xml>]   filled example (fictional company)
saft build    <filled.xlsx | file.xml> [out-folder]  validate, write the XML under the NRA name, check the XSD
saft export   <file.xml> <out.xlsx>                  XML back to Excel
saft sign     <file.xml> [--thumbprint <hex> | --pfx <file.pfx> [--password <pw>]] [--attached]
saft verify   <signature.p7s|.p7m> [file.xml]
saft certs | import | validate-xml | extract-reference

# exports of the accounting software
saft source-check <folder | report.xls ...>                     check the reports and the reports against each other
saft source-build <folder> --month <yyyy-MM> [--db <file.db>] [--out <folder>] [--workbooks <folder>] [--log <file.md>] [--allow-errors]
                                                                 import into the client database, assemble the month, build the XML
saft client-import <workbook.xlsx ...> --client <EIK>           import filled workbooks
```

### Roadmap
1. Excel templates, XML and signature: done.
2. Validation before the file is built: done.
3. Parsers for the accounting software's exports, a client database and decisions on findings: test version 1.1. It awaits the answers to the [questions for confirmation](docs/For_Confirmation.md).
