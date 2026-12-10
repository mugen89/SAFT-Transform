# SAF-T: липсваща информация / Missing information

Работен документ, 07.12.2026. Какво не дават шестте отчета на счетоводната програма за месечния файл (M), откъде да го вземем и къде се въвежда в SAF-T Transform 1.1. Списъкът е по образеца за януари 2026. Предишният списък, писан преди образците: [requirements.md](requirements.md). Въпросите за потвърждение: [For_Confirmation.md](For_Confirmation.md).
A working document, 7 December 2026. [English version below](#english).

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
| 3 | **„Част от група“** (1–5) и при 3 или 4 — крайното предприятие майка | Да | „Клиенти“ › „Група и собственици“ | Веднъж | Клиентът |
| 4 | **Банкови сметки на фирмата (IBAN)** | Да, поне една | „Клиенти“ › „Банкови сметки“. IBAN-ите в имената на сметките 503/504 се добавят при импорта. | Веднъж | Клиентът |
| 5 | **Действителни собственици** по ЗМИП | Ако има | „Клиенти“ › „Група и собственици“ (или „Заглавна част в Excel“ и „Зареди заглавна част от Excel“) | Веднъж | Клиентът |
| 6 | **Адрес на всеки клиент и доставчик:** населено място и държава (улицата по желание) | Да | „Регистър на контрагенти“ (общ за всички клиенти, раздел 4), „Съпоставяне“ › „Контрагенти“ или файл „Контрагенти“ | Веднъж за контрагент — регистърът го дава и на другите клиенти; новите всеки месец | Регистърът; проверка във VIES за ДДС номерата от ЕС; списък на контрагентите от програмата, ако може да се експортира |
| 7 | **ЕИК, ЕГН или ДДС номер** на контрагентите със заместител (999…, „1111111111“) | Желателно; иначе вътрешен код (Q4) | „Контрагенти“ | При поява | Счетоводителят |
| 8 | **Продукти:** код, описание, стока или услуга, код по КН (за услуги 00000000), мерна единица | Да за всеки ред на фактура. Продукт „0“ е допустим само за разходи и ДМА, които не са стоки. | „Съпоставяне“ › „Продукти“ или файл „Продукти“. Програмата предлага по един продукт за сметка на прихода. | Веднъж; новите при поява | Номенклатурата на стоките в програмата за фактуриране |
| 9 | **Редове на фактурите:** продукт, количество, мярка, единична цена, разбивка при няколко реда | Да | „Месечен файл“ › „Редове на фактурите“ или файлът „Редове на фактурите“ за месеца; или опцията „Количество 1, когато липсва“ (Q3) | Всеки месец | Програмата за фактуриране или касовият апарат |
| 10 | **Потвърждение на съпоставянето на сметките** към сметкоплана на НАП. Специален случай: сметка 489 (Q9). | Да | „Съпоставяне“ › „Сметки“ или файл „Сметки“. Колоната „Защо и колко сигурно“ и отметката „Само за проверка“ показват догадките и съмнителните. При нестандартен сметкоплан: AI асистент или копиране от клиент със същия сметкоплан („Нестандартен сметкоплан“). | Веднъж; новите сметки при поява | Счетоводителят |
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
3. „Месечен файл“ › „Създай“: списъкът показва какво липсва (грешки) и какво не е потвърдено (`SA-Q…`). Лентата „Поправи наведнъж“ над него групира бележките по вид: бутонът на вида показва само тях, а стрелката отваря мястото, където се поправят всички наведнъж. Двоен клик (или Enter) върху бележка отваря формата, където се поправя, на нейния ред и поле: контрагента в регистъра, сметката, продукта, реда на фактурата или данните на фирмата.
4. „Регистър на контрагенти“: държавата и населеното място на контрагентите без адрес (ред 6, раздел 4).
5. „Месечен файл“ › „Редове на фактурите“: количеството на всеки ред (единичната цена се изчислява от стойността), мярката и продуктът. „Запиши редовете“ създава месеца отново.
6. Или в Excel: „Файлове за попълване“ — четири файла (Сметки, Контрагенти, Продукти, Редове на фактурите) само с това, което липсва. Попълнете жълтите колони и ги заредете с „Импорт на попълнени файлове“.
7. „Създай“ отново, докато грешките станат 0.
8. Прегледайте предупрежденията, запишете XML и го подпишете.

### 4. Регистър на контрагенти
Най-честата грешка в месечния файл е контрагент без населено място или държава. Регистърът пази адреса на всеки контрагент веднъж, за всички клиенти.
- **Как се пълни:**
  - от контрагентите на клиентите при всеки запис (регистърът попълва само своите празни полета);
  - от въведеното във формата „Регистър на контрагенти“;
  - от проверката във VIES;
  - от AI асистент — след преглед и запис (вижте по-долу).
- **Как се ползва:** при импорта, при „Създай“ и при отваряне на формата празните полета на контрагента се попълват от регистъра. Това става, когато съвпада ЕИК, ДДС номер или регистрационен номер (за регистрационния номер — при същата държава или същото име). Съвпадение само по име е предложение и се приема с бутон.
- **Физическите лица** (с ЕГН или ЛНЧ) не влизат в регистъра.
- **Контрагенти на клиента** (отделен таб): контрагентите на избрания клиент и откъде са ЕИК, ДДС номерът и адресът — отчети (импорт), Excel (импорт), ръчно, VIES, AI или общ регистър — заедно с резултата от проверката във VIES. Таб „Общ регистър“ по подразбиране показва само контрагентите на избрания клиент.
- **Поправка в регистъра** се пренася при всички клиенти, чийто контрагент няма собствена стойност.
- **Поправка в контрагента:** ако регистърът е научил стойността от същия клиент и записът не е отбелязан като проверен, поправката — и изтриването — влиза и в регистъра, а оттам при другите клиенти, които са я взели от регистъра. Стойност от VIES, от друг клиент или въведена в регистъра се поправя в „Общ регистър“; изтрита само при клиента, тя се попълва отново и програмата го казва при записа.
- **VIES** (регистърът на ЕС за ДДС номерата):
  - проверява се само с бутон: ДДС номерата от ЕС, а за българска фирма само с ЕИК — „BG“ + ЕИК;
  - фирма, която не е регистрирана по ДДС, остава за AI;
  - Германия и Испания не дават адрес;
  - всеки номер се проверява най-много веднъж на 24 часа.
- **Попълване от VIES и с AI** („За попълване“, четири стъпки):
  1. „Провери във VIES“ — избраните редове или всички показани. Безплатно и по официалните данни, затова е първо.
  2. „Експорт за AI“ — файл „Контрагенти за AI“ с останалите: име, роля (клиент/доставчик) и каквото вече е известно. Без името на клиента, без суми, без бележки; физическите лица (ЕГН/ЛНЧ, сметки 42…, имена на хора) не влизат. Които VIES още не е проверявал, първо се предлагат на VIES.
  3. „Шаблони за AI“ — указания за Claude или ChatGPT (нужно е търсене в интернет): търси първо по номера, после по името (счетоводителите често пишат имената на български, съкратено или без правната форма), в официалните регистри; оценява всеки ред с „Висока“, „Средна“ или „Ниска“ сигурност и пише официалното име и източника.
  4. „Импорт от AI“ — „Висока“ и „Средна“ попълват само празните полета; различна стойност само се отбелязва; номера на друга фирма не променят нищо; „Ниска“ не се прилага — въпросът на AI е в колоната „AI“. После ДДС номерата, които AI е намерил, може да се проверят във VIES: невалиден номер отменя предложението. Нищо не се записва преди „Запиши“.
- **Подсказки за държавата:** по ДДС префикса, по азбуката или по правната форма в името (например ЕООД → BG, Kft → HU). Неясните форми (LLC, Ltd, GmbH, SRL) не дават подсказка.
- **Червените бутони „ТЕСТ“** (само в тестовите версии): попълват избраните контрагенти с тестова държава и населено място, за да се изпробва месечният файл.
  - Тестовите стойности не влизат в регистъра.
  - Месечният файл предупреждава за тях (`SA-B-TEST`).
  - „ТЕСТ: премахни тестовите“ ги маха.

### 5. Въпроси за източниците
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
| 3 | **"Part of a group"** (1–5) and, for 3 or 4, the ultimate parent | Yes | "Clients" › "Group and owners" | Once | The client |
| 4 | **The company's bank accounts (IBAN)** | Yes, at least one | "Clients" › "Bank accounts". IBANs that appear in the names of accounts 503/504 are added on import. | Once | The client |
| 5 | **Beneficial owners** under the AML Act | If any | "Clients" › "Group and owners" (or "Header to Excel", then "Load header from Excel") | Once | The client |
| 6 | **The address of every customer and supplier:** city and country (street optional) | Yes | "Counterparty register" (shared by all clients, section 4), "Mapping" › "Parties" or the parties workbook | Once per party — the register gives it to the other clients too; new ones each month | The register; a VIES look-up for EU VAT numbers; a party list from the program, if it can export one |
| 7 | **EIK, EGN or VAT number** of parties with a placeholder (999…, "1111111111") | Recommended; otherwise an internal ID (Q4) | "Parties" | When they appear | The accountant |
| 8 | **Products:** code, description, goods or service, CN code (00000000 for services), unit of measure | Yes, for every invoice line. Product "0" is allowed only for expenses and for fixed assets that are not goods. | "Mapping" › "Products" or the products workbook. The program suggests one product per revenue account. | Once; new ones when they appear | The goods list of the invoicing program |
| 9 | **Invoice lines:** product, quantity, unit, unit price, the split when there are several lines | Yes | "Monthly file" › "Invoice lines" or the month's invoice lines workbook; or the option "Quantity 1 when unknown" (Q3) | Every month | The invoicing program or the till |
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
3. "Monthly file" › "Build": the list shows what is missing (errors) and what is not confirmed (`SA-Q…`). The "Fix all at once" strip above it groups the findings by kind: a kind's button shows only those, and the arrow opens the place where all of them are fixed at once. A double-click (or Enter) on a finding opens the form where it is fixed, at its row and field: the party in the register, the account, the product, the invoice line or the company data.
4. "Counterparty register": the country and city of the parties without an address (row 6, section 4).
5. "Monthly file" › "Invoice lines": the quantity of each line (the unit price is worked out from the amount), the unit and the product. "Save the lines" builds the month again.
6. Or in Excel: "Workbooks to fill in" — four workbooks (accounts, parties, products, invoice lines) with only what is missing. Fill in the yellow columns and load them with "Import filled workbooks".
7. "Build" again until there are no errors.
8. Review the warnings, save the XML and sign it.

### 4. The counterparty register
The most common error in the monthly file is a party without a city or country. The register keeps each party's address once, for all clients.
- **How it is filled:**
  - from the clients' parties on every save (the register only fills its own empty fields);
  - from what is entered in the "Counterparty register" form;
  - from the VIES look-up;
  - from an AI assistant — after review and save (see below).
- **How it is used:** on import, on "Build" and when the form opens, a party's empty fields are filled from the register. This happens when the EIK, the VAT number or the registration number matches (for the registration number, with the same country or the same name). A match by name only is a suggestion, accepted with a button.
- **Natural persons** (with an EGN or LNC) are not added to the register.
- **The client's counterparties** (a tab of its own): the selected client's parties and where their EIK, VAT number and address came from — reports (import), Excel (import), by hand, VIES, AI or the shared register — with the VIES result. The "Shared register" tab shows only the selected client's parties by default.
- **A correction in the register** reaches every client whose party has no value of its own.
- **A correction in a party:** when the register learned the value from the same client and the entry is not marked as checked, the correction — a removal too — goes into the register, and from there to the other clients that took the value from the register. A value from VIES, from another client or typed in the register is corrected under "Shared register"; removed only at the client, it is filled in again, and the program says so on saving.
- **VIES** (the EU register of VAT numbers):
  - it is queried only on a click: the EU VAT numbers, and for a Bulgarian company with only an EIK, "BG" + the EIK;
  - a company not registered for VAT is left for the AI;
  - Germany and Spain give no address;
  - each number is checked at most once in 24 hours.
- **Fill in from VIES and with AI** ("To fill in", four steps):
  1. "Look up in VIES" — the selected rows, or all shown. Free and official, so it comes first.
  2. "Export for AI" — a "Контрагенти за AI" workbook with the rest: name, role (customer/supplier) and whatever is known already. No client name, no amounts, no notes; natural persons (EGN/LNC, 42… accounts, names of people) are left out. Those VIES has not been asked about yet are offered to VIES first.
  3. "AI templates" — instructions for Claude or ChatGPT (web search is needed): search by the numbers first, then by the name (accountants often write names in Bulgarian, shortened or without the legal form), in the official registers; rate each row "Висока", "Средна" or "Ниска" and give the official name and the source.
  4. "Import from AI" — high and medium fill the empty fields only; a different value is only noted; another company's numbers change nothing; low is not applied — the AI's question is in the "AI" column. Then the VAT numbers the AI found can be checked in VIES: an invalid one undoes the proposal. Nothing is saved before "Save".
- **Country hints:** from the VAT prefix, the script, or the legal form in the name (for example ЕООД → BG, Kft → HU). Ambiguous forms (LLC, Ltd, GmbH, SRL) give no hint.
- **The red "TEST" buttons** (test versions only): they fill the selected parties with a test country and city, to try out the monthly file.
  - Test values never reach the register.
  - The monthly file warns about them (`SA-B-TEST`).
  - "TEST: remove test values" takes them out.

### 5. Questions about the sources
- [ ] Can the program export the list of parties with their addresses?
- [ ] Is there a goods and services list with CN codes and units? In which program?
- [ ] Where can the invoice lines (item, quantity, price) come from?
- [ ] Who fills in each client's company details, and by when?
