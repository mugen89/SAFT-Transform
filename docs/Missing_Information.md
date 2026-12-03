# SAF-T: липсваща информация / Missing information

Работен документ, 03.12.2026. Какво не дават шестте отчета на счетоводната програма за месечния файл (M), откъде да го вземем и къде се въвежда в SAF-T Transform 1.1. Списъкът е по образеца за януари 2026. Предишният списък, писан преди образците: [requirements.md](requirements.md). Въпросите за потвърждение: [For_Confirmation.md](For_Confirmation.md).
A working document, 3 December 2026. [English version below](#english).

## Български

### Накратко
- **Отчетите покриват счетоводната част:**
  - сметките и салдата им;
  - статиите;
  - клиентите и доставчиците по подсметки, с ЕИК или ДДС номер;
  - заглавните данни на фактурите от дневниците по ДДС;
  - плащанията, от статиите по каса и банка.
- **Липсват:**
  - данните за фирмата;
  - адресите на контрагентите;
  - стоките и услугите (продуктите);
  - количествата и единичните цени на редовете на фактурите.

  Освен това съпоставянето на сметките със сметкоплана на НАП се предлага автоматично и трябва да се потвърди.
- **Как се въвежда:** в програмата или чрез четирите Excel файла. Всичко се пази при клиента и се ползва всеки месец. Месечно се добавят само редовете на фактурите и новите контрагенти, продукти и сметки.

### 1. Какво липсва

| # | Данни | Задължително | Къде се въвежда | Колко често | Откъде да дойде |
|---|---|---|---|---|---|
| 1 | **Адрес на фирмата:** населено място и държава (улица, номер и пощенски код по желание) | Да | „Клиенти“ | Веднъж | Счетоводителят |
| 2 | **Лице за контакт** с телефон или e-mail | Желателно; без него се подава празна структура | „Клиенти“ | Веднъж | Счетоводителят |
| 3 | **„Част от група“** (1–5) и при 3 или 4 — крайното предприятие майка | Да | „Клиенти“; крайното предприятие майка — чрез „Заглавна част в Excel“ | Веднъж | Клиентът |
| 4 | **Банкови сметки на фирмата (IBAN)** | Да, поне една | „Клиенти“. IBAN-ите в имената на сметките 503/504 се добавят при импорта. | Веднъж | Клиентът |
| 5 | **Действителни собственици** по ЗМИП | Ако има | „Клиенти“ › „Заглавна част в Excel“: попълнете листа и „Зареди заглавна част от Excel“ | Веднъж | Клиентът |
| 6 | **Адрес на всеки клиент и доставчик:** населено място и държава (улицата по желание) | Да | „Съпоставяне“ › „Контрагенти“ или файл „Контрагенти“ | Веднъж за контрагент; новите всеки месец | Списък на контрагентите от програмата, ако може да се експортира |
| 7 | **ЕИК, ЕГН или ДДС номер** на контрагентите със заместител (999…, „1111111111“) | Желателно; иначе вътрешен код (Q4) | „Контрагенти“ | При поява | Счетоводителят |
| 8 | **Продукти:** код, описание, стока или услуга, код по КН (за услуги 00000000), мерна единица | Да за всеки ред на фактура. Продукт „0“ е допустим само за разходи и ДМА, които не са стоки. | „Съпоставяне“ › „Продукти“ или файл „Продукти“. Програмата предлага по един продукт за сметка на прихода. | Веднъж; новите при поява | Номенклатурата на стоките в програмата за фактуриране |
| 9 | **Редове на фактурите:** продукт, количество, мярка, единична цена, разбивка при няколко реда | Да | Файл „Редове на фактурите“ за месеца; или опцията „Количество 1, когато липсва“ (Q3) | Всеки месец | Програмата за фактуриране или касовият апарат |
| 10 | **Потвърждение на съпоставянето на сметките** към сметкоплана на НАП. Специален случай: сметка 489 (Q9). | Да | „Съпоставяне“ › „Сметки“ или файл „Сметки“ | Веднъж; новите сметки при поява | Счетоводителят |
| 11 | **Валута на валутните сметки,** когато „Мярка“ не я посочва | Да за валутните редове | „Съпоставяне“ › „Сметки“, колона „Валута“ | Веднъж | Счетоводителят |
| 12 | **Данъчен код на документ без ДДС** в дневника (протоколи и др.) | Да | Решение по бележката в „Месечен файл“ | По документ | Счетоводителят (Q2) |

### 2. Какво не липсва
Идва от отчетите, без ръчна работа:
- сметкопланът;
- началните и крайните салда по сметки и подсметки;
- статиите на главната книга;
- клиентите и доставчиците с ЕИК или ДДС номер и салдата им по подсметки;
- заглавните данни на фактурите (вид, номер, дата, контрагент, основа и ДДС по колони) и статиите им;
- плащанията (каса, банка, прихващания).

### 3. Как се попълва в програмата
1. „Счетоводен софтуер А“ › „Импорт на отчети“: заредете папката с шестте отчета. Клиентът се създава или се разпознава по ЕИК.
2. „Клиенти“: попълнете данните за фирмата (редове 1–5 по-горе).
3. „Месечен файл“ › „Създай“: списъкът показва какво липсва (грешки) и какво не е потвърдено (`SA-Q…`).
4. „Файлове за попълване“: четири Excel файла (Сметки, Контрагенти, Продукти, Редове на фактурите) само с това, което липсва. Попълнете жълтите колони.
5. „Импорт на попълнени файлове“, после отново „Създай“, докато грешките станат 0.
6. Прегледайте предупрежденията, запишете XML и го подпишете.

### 4. Въпроси за източниците
- [ ] Може ли програмата да експортира списъка на контрагентите с адресите им?
- [ ] Има ли номенклатура на стоките и услугите с код по КН и мерна единица? В коя програма е?
- [ ] Откъде могат да дойдат редовете на фактурите (стока, количество, цена)?
- [ ] Кой попълва данните за фирмата на всеки клиент и до кога?

---

## English

### In short
- **The reports cover the accounting part:**
  - the accounts and their balances;
  - the entries;
  - customers and suppliers on sub-accounts, with an EIK or VAT number;
  - the invoice headers from the VAT ledgers;
  - the payments, from the cash and bank entries.
- **Missing:**
  - the company details;
  - the parties' addresses;
  - the goods and services (products);
  - the quantities and unit prices of the invoice lines.

  The mapping of accounts to the NRA chart is also suggested automatically and has to be confirmed.
- **How it is entered:** in the program or through the four Excel workbooks. Everything is stored with the client and reused every month. Each month only the invoice lines and any new parties, products and accounts are added.

### 1. What is missing

| # | Data | Required | Where it is entered | How often | Where it can come from |
|---|---|---|---|---|---|
| 1 | **Company address:** city and country (street, number and postal code optional) | Yes | "Clients" | Once | The accountant |
| 2 | **Contact person** with a telephone or e-mail | Recommended; without it an empty structure is filed | "Clients" | Once | The accountant |
| 3 | **"Part of a group"** (1–5) and, for 3 or 4, the ultimate parent | Yes | "Clients"; the ultimate parent through "Header to Excel" | Once | The client |
| 4 | **The company's bank accounts (IBAN)** | Yes, at least one | "Clients". IBANs that appear in the names of accounts 503/504 are added on import. | Once | The client |
| 5 | **Beneficial owners** under the AML Act | If any | "Clients" › "Header to Excel": fill in the sheet, then "Load header from Excel" | Once | The client |
| 6 | **The address of every customer and supplier:** city and country (street optional) | Yes | "Mapping" › "Parties" or the parties workbook | Once per party; new ones each month | A party list from the program, if it can export one |
| 7 | **EIK, EGN or VAT number** of parties with a placeholder (999…, "1111111111") | Recommended; otherwise an internal ID (Q4) | "Parties" | When they appear | The accountant |
| 8 | **Products:** code, description, goods or service, CN code (00000000 for services), unit of measure | Yes, for every invoice line. Product "0" is allowed only for expenses and for fixed assets that are not goods. | "Mapping" › "Products" or the products workbook. The program suggests one product per revenue account. | Once; new ones when they appear | The goods list of the invoicing program |
| 9 | **Invoice lines:** product, quantity, unit, unit price, the split when there are several lines | Yes | The month's invoice lines workbook, or the option "Quantity 1 when unknown" (Q3) | Every month | The invoicing program or the till |
| 10 | **Confirmation of the account mapping** to the NRA chart. Special case: account 489 (Q9). | Yes | "Mapping" › "Accounts" or the accounts workbook | Once; new accounts when they appear | The accountant |
| 11 | **Currency of currency accounts,** when "Мярка" does not name it | Yes, for currency lines | "Mapping" › "Accounts", column "Currency" | Once | The accountant |
| 12 | **Tax code of a document without VAT** in the ledger (protocols and others) | Yes | A decision on the finding in "Monthly file" | Per document | The accountant (Q2) |

### 2. What is not missing
It comes from the reports, with no manual work:
- the chart of accounts;
- the opening and closing balances of accounts and sub-accounts;
- the general ledger entries;
- customers and suppliers with an EIK or VAT number, and their balances on sub-accounts;
- the invoice headers (type, number, date, party, base and VAT by column) and their entries;
- the payments (cash, bank, offsets).

### 3. How to fill it in with the program
1. "Accounting software A" › "Import reports": load the folder with the six reports. The client is created, or recognised by its EIK.
2. "Clients": fill in the company details (rows 1–5 above).
3. "Monthly file" › "Build": the list shows what is missing (errors) and what is not confirmed (`SA-Q…`).
4. "Workbooks to fill in": four Excel workbooks (accounts, parties, products, invoice lines) with only what is missing. Fill in the yellow columns.
5. "Import filled workbooks", then "Build" again until there are no errors.
6. Review the warnings, save the XML and sign it.

### 4. Questions about the sources
- [ ] Can the program export the list of parties with their addresses?
- [ ] Is there a goods and services list with CN codes and units? In which program?
- [ ] Where can the invoice lines (item, quantity, price) come from?
- [ ] Who fills in each client's company details, and by when?
