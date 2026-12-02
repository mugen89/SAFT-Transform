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

### Какво се проверява
Задължителните полета и форматите, кодовете от номенклатурите на НАП, контролните цифри на ЕИК, ЕГН, ДДС номер и IBAN, равенството дебит = кредит, сверката на салдата, връзките между секциите, броевете и сумите и XSD схемата. Грешките спират създаването на XML; предупрежденията изискват преглед.

### Етапи
1. Excel шаблони, XML и подпис: готово.
2. Проверка преди създаването на файла: готово.
3. Автоматично прехвърляне на данни от счетоводния софтуер (парсери): предстои, след като уточним източниците на данни.

## English

### How it works
1. Download `SaftTransform-<version>-win-x64.zip` from Releases, unzip it and run `SaftTransform.exe`. It needs Windows 10 or 11 (64-bit); nothing is installed.
2. "Excel templates" → choose the file type (monthly M, on demand D, annual A) → "Create template". "Create example" gives a filled model for the fictional company "Демо Търговия ЕООД".
3. Fill in the sheets, one row per record. The header colour shows whether a field is required, and its comment explains the field.
4. "Import & validate" → load the file. Each error points to the sheet and cell.
5. "XML & signature" → create the XML under the file name the NRA requires and sign it with a QES (smart card, token or PFX file).
6. Try the file in the NRA test e-service before filing it.

The "Guide" page in the application explains who files what and when, how the sections of the file connect, every check, signing and filing.

### For developers
| Folder | Contents |
|---|---|
| `src/SaftTransform.Core` | Data model, Excel templates (ClosedXML), import and export, validation, XML writer, XSD check, CAdES signing. Embeds XSD 1.0.3 and the NRA nomenclatures. |
| `src/SaftTransform.App` | WPF desktop application (.NET 8, WPF-UI), Bulgarian and English, light and dark. |
| `src/SaftTransform.Cli` | The `saft` command line. |
| `tests/SaftTransform.Tests` | xUnit tests. |
| `docs/SAF-T-Guide.html` | The bilingual guide embedded in the application. |
| `tools/guide_checks.py` | Regenerates the guide's list of checks from the validator source. |
| `Official Files/` | NRA schema, Appendix 1 samples and the Appendix 2 structure definition. |

```
dotnet build
dotnet test
python -X utf8 tools/guide_checks.py          # after changing validation messages
SaftTransform.exe --screenshots <folder>      # renders every page (BG/EN, light/dark) to PNG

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
```

### Roadmap
1. Excel templates, XML and signature: done.
2. Validation before the file is built: done.
3. Parsers that turn exports from the accounting software into the templates or the XML: next, once the data sources are agreed.
