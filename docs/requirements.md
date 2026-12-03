# SAF-T: какво трябва да подготвим / What we need to prepare

Работен документ за обсъждане със счетоводителите, 02.12.2026. Полетата и сроковете са по шаблоните и ръководството на SAF-T Transform 1.0.0 (схема на НАП 1.0.3; ДОПК, чл. 71з–71к).
A working document for the meeting with the accountants, 2 December 2026. [English version below](#english).

## Български

### Накратко
- Оборотната ведомост и хронологията покриват счетоводната част на месечния файл: сметките със салдата и статиите. Главната книга е за сверка.
- За месечния файл трябват още: контрагентите и салдата им, фактурите с редовете им, плащанията и списъкът на стоките и услугите.
- Веднъж за всеки клиент: данните за фирмата и съответствието на сметките и на ставките по ДДС с номенклатурите на НАП.
- Файлът за запасите (D) и годишният файл (A) идват от складовото отчитане и от регистъра на дълготрайните активи. Трите справки не ги покриват.

### 1. Файлове и срокове

| Файл | Съдържание | Срок |
|---|---|---|
| **M**, месечен | Счетоводните данни за един месец | До края на следващия месец |
| **D**, при поискване | Материалните запаси за период, посочен от НАП | В срока от искането; НАП може да го изисква от 01.07.2026 |
| **A**, годишен | Дълготрайните активи за годината | До 30.06 на следващата година |

Задължението влиза на етапи. От 01.01.2026 подават големите предприятия, които отговарят и на условие за нетните приходи или за платените данъци и осигуровки за 2023 г. Следващите категории влизат постепенно, а от 01.01.2030 подават всички регистрирани по ЗДДС. За всеки клиент трябва да знаем от кога е задължен. За задължените от 2026 г. първият годишен файл (за 2026 г.) е до 30.06.2027.

### 2. Месечен файл (M)

#### 2.1 Какво дават сегашните справки

| Справка | Част от файла | Какво трябва да съдържа | Достатъчна ли е? |
|---|---|---|---|
| Оборотна ведомост | Лист „Сметкоплан“ | Всяка сметка на нивото, на което осчетоводяваме: номер, наименование, начално и крайно салдо (дебит или кредит) | Да |
| Хронология | Лист „Главна книга“ (статиите) | За всяка статия: номер, дата на документа, дата на осчетоводяване (ако е различна), описание. За всеки ред: сметка, дебит или кредит, номер на документа, а при разчетните сметки и контрагентът (ЕИК, ДДС №, ЕГН или код от списъка с контрагенти) | Да, ако всеки ред по разчетна сметка има контрагент |
| Главна книга | Сверка | Обороти по сметки. Ако е по кореспондиращи сметки, от нея може да се попълни и незадължителният лист „Кореспонденции“ | За сверка |

- Листът „Главна книга“ в шаблона съдържа статиите, затова се попълва от хронологията, а не от справката „Главна книга“.
- Ако редът няма контрагент, програмата попълва собствената фирма; тогава във файла движенията по разчетните сметки не са разпределени по контрагенти.
- Номерът на статията свързва статиите с фактурите и плащанията, затова трябва да е един и същ навсякъде.

#### 2.2 Какво трябва да добавим

1. **Контрагенти.** За всеки клиент и доставчик: ЕИК, ДДС № или ЕГН (за чуждестранно лице — ДДС или данъчен номер), наименование, населено място и държава. Улицата не е задължителна. Всеки контрагент от хронологията, фактурите и плащанията трябва да е в списъка, иначе НАП връща грешка.
2. **Салда по контрагенти** (оборотна ведомост по контрагенти). Начално и крайно салдо на всеки контрагент по всяка разчетна сметка (напр. 401, 411, 412). Клиент с две разчетни сметки се посочва два пъти, с отделни салда. Вземанията и задълженията не се компенсират: лице, което е и клиент, и доставчик, е и в двата списъка.
3. **Фактури за продажби, с редовете им.** За всеки документ: вид (01 фактура, 02 дебитно известие, 03 кредитно известие, 09 протокол, 81 отчет за продажбите), номер, дата, клиент, разчетна сметка и номерът на статията, с която е осчетоводен. За всеки ред: код на стоката или услугата, количество, единична цена, стойност без ДДС, сметка на прихода (напр. 702, 703), код по ДДС от номенклатурата на НАП и сума на ДДС.
4. **Фактури за покупки, с редовете им.** Същите данни, с доставчика и сметката на покупката (напр. 302, 304).

   Заглавните данни на фактурите (вид, номер, дата, контрагент, данъчна основа, ДДС) се съдържат и в дневниците по ДДС (`PRODAGBI.TXT`, `POKUPKI.TXT`). Форматът им е определен от НАП и е еднакъв във всяка програма. Редовете на фактурите (стока, количество, цена) обаче не са в дневниците.
5. **Плащания.** Всяко плащане по каса и банка и всяко прихващане: номер, дата, начин на плащане (01 в брой, 02 прихващане, 03 безкасово), описание и номер на статията. За всеки ред: контрагент, разчетна сметка, дебит или кредит и сума. Могат да се изведат от хронологията: статиите по каса и банка (501–504) и прихващанията между разчетни сметки.
6. **Стоки и услуги.** Код, наименование, код по Комбинираната номенклатура (КН, 8 цифри; за услуги 00000000), мерна единица и съответната ѝ единица от номенклатурата на НАП. Кодовете трябва да съвпадат с тези в редовете на фактурите.

#### 2.3 Веднъж за всеки клиент

Въвеждат се веднъж и се ползват всеки месец:
- **Данни за фирмата:** ЕИК, наименование, ДДС №, адрес, лице за контакт; дали е част от група и, ако е, крайното предприятие майка.
- **Банкови сметки:** всички IBAN, с банката.
- **Действителни собственици** по ЗМИП: име и ЕГН; за чужденец — име на латиница, гражданство и държава на пребиваване.
- **Съответствие на сметките:** всяка сметка от сметкоплана на клиента към сметка от сметкоплана на НАП (360 сметки) и видът ѝ: активна, пасивна или активно-пасивна.
- **Съответствие по ДДС:** всяка ставка или вид операция към код на НАП (напр. 100211 „Данъчна основа на облагаемите доставки със ставка 20 %“).
- **Мерни единици:** нашите единици към номенклатурата на НАП.

Данъчната таблица и таблицата на мерните единици във файла програмата съставя сама от използваните кодове.

### 3. Файл при поискване (D): материални запаси

Идва от складовото отчитане (в нашата програма или в програмата на клиента). Нужни са:
1. **Наличности** по склад и стока в началото и в края на периода: склад, код на стоката, вид запас (10 материали, 20 продукция, 30 стоки, 40 незавършено производство, 50 инвестиция в материален запас), мерна единица, количество, стойност и единична цена в началото и в края. За склад се смятат и производствените площадки и превозните средства със стоки на път.
2. **Складови движения** (документите): номер, дата, вид движение по номенклатурата на НАП (напр. 10 покупка, 30 продажба, 40 и 50 връщане, 80 вътрешен трансфер, 110 и 120 корекция от инвентаризация), вид и номер на документа (напр. стокова разписка) и кой го е въвел.
3. **Редове на движенията:** код на стоката, количество, мерна единица, стойност, сметка и номер на статията.
4. **Стоките и мерните единици** — със същите кодове като в месечния файл.
5. **Собственици на запаси** — само ако в склада има чужди стоки (напр. на консигнация).

### 4. Годишен файл (A): дълготрайни активи

Идва от регистъра на дълготрайните активи (в нашата програма или другаде). Нужни са:
1. **Регистър на активите:** инвентарен номер, наименование, сметка (напр. 202 сгради, 205 машини, 206 транспортни средства), дата на придобиване и на въвеждане в експлоатация, доставчик (наименование, ЕИК или ДДС №, населено място, държава).
2. **Счетоводен амортизационен план:** отчетна стойност, полезен живот, метод и норма, амортизация за годината, натрупана амортизация, балансова стойност в началото и в края.
3. **Данъчен амортизационен план:** категория, данъчна амортизируема стойност, годишна норма, брой месеци, данъчна амортизация за годината, натрупана данъчна амортизация, данъчна стойност в края.
4. **Движения на активите през годината:** придобиване, продажба, амортизация, вътрешен трансфер, брак, преоценка, обезценка и др. За всяко: номер, инвентарен номер, вид, дата, сума, балансова стойност след движението, номер на статията, а при покупка и продажба — и контрагентът.

Доставчикът се изисква за всеки актив, включително за придобитите преди години.

### 5. Формат на експортите

- Excel или CSV, по един ред на запис, без междинни сборове, заглавия на страници и обединени клетки. PDF и справки за печат не стават.
- Кодове, а не само наименования: номер на сметка, ЕИК или ДДС №, код на стоката.
- Едни и същи кодове във всички справки.
- Суми в евро с 2 знака, сторното с минус; при валутни операции — и валутата, и сумата във валута.
- Един и същ номер на статията в хронологията, фактурите и плащанията.
- Примерен експорт за един месец, с измислени или анонимизирани данни, по който да подготвим автоматичното прехвърляне (етап 3).

### 6. Въпроси за срещата

- [ ] Кои клиенти са задължени и от кога?
- [ ] Показва ли хронологията контрагента (ЕИК, ДДС №, ЕГН или код от списъка) на всеки ред по разчетна сметка?
- [ ] Може ли всяка справка да се изведе в Excel или CSV, по един ред на запис?
- [ ] Има ли оборотна ведомост по контрагенти, по разчетни сметки?
- [ ] Къде са редовете на фактурите и на отчетите за продажбите (стока, количество, цена): в нашата програма или в програмата на клиента за фактуриране или за касовия апарат?
- [ ] Пази ли се към всяка фактура номерът на статията, с която е осчетоводена?
- [ ] Има ли списък на стоките и услугите? С кодове по КН ли е?
- [ ] Кой ще съпостави сметките на всеки клиент със сметкоплана на НАП?
- [ ] Кои клиенти водят склада и дълготрайните активи в нашата програма и кои другаде?
- [ ] Кои данни ще въвеждаме ръчно и кои трябва да идват автоматично?
- [ ] Кой ще даде примерни експорти и до кога?

---

## English

### In short
- The trial balance (Оборотна ведомост) and the journal (Хронология) cover the accounting part of the monthly file: the accounts with their balances, and the entries. The general ledger (Главна книга) is for cross-checking.
- The monthly file also needs the parties and their balances, the invoices with their lines, the payments, and the list of goods and services.
- Once per client: the company details, and the mapping of accounts and VAT rates to the NRA code lists.
- The stock file (D) and the annual file (A) come from the stock records and the fixed-asset register. The three reports don't cover them.

### 1. Files and deadlines

| File | Contents | Due |
|---|---|---|
| **M**, monthly | The accounting data for one month | By the end of the following month |
| **D**, on demand | Inventory for a period the NRA names | By the date in the request; the NRA can request it from 1 July 2026 |
| **A**, annual | Fixed assets for the year | By 30 June of the following year |

The obligation starts in stages. Since 1 January 2026, large enterprises file if they also meet a condition on net revenue or on taxes and social security paid for 2023. Further categories follow, and from 1 January 2030 every VAT-registered enterprise files. We need to know when each client's obligation starts. For clients obliged since 2026, the first annual file (for 2026) is due by 30 June 2027.

### 2. Monthly file (M)

#### 2.1 What the current reports give

| Report | Part of the file | What it must contain | Enough? |
|---|---|---|---|
| Trial balance (Оборотна ведомост) | "Сметкоплан" sheet | Every account at the level we post to: number, name, opening and closing balance (debit or credit) | Yes |
| Journal (Хронология) | "Главна книга" sheet (the entries) | For each entry: number, document date, posting date (if different), description. For each line: account, debit or credit, document number and, on settlement accounts, the party (EIK, VAT no., EGN or a code from the party list) | Yes, if every line on a settlement account names the party |
| General ledger (Главна книга) | Cross-check | Turnover by account. If it shows turnover by corresponding account, it can also fill the optional "Кореспонденции" sheet | For cross-checking |

- The template's "Главна книга" sheet holds the entries, so it is filled from the journal, not from the general ledger report.
- If a line has no party, the program puts your own company there; the file then shows the movements on settlement accounts without a breakdown by party.
- The entry number links entries with invoices and payments, so it must be the same everywhere.

#### 2.2 What we need to add

1. **Parties.** For every customer and supplier: EIK, VAT no. or EGN (for a foreign party, its VAT or tax number), name, city and country. The street address is optional. Every party in the journal, invoices and payments must be on the list, or the NRA returns an error.
2. **Balances by party** (a trial balance by party). The opening and closing balance of every party on every settlement account (e.g. 401, 411, 412). A customer on two settlement accounts is listed twice, with separate balances. Receivables and payables are not netted: a party that is both a customer and a supplier is on both lists.
3. **Sales invoices, with their lines.** For each document: type (01 invoice, 02 debit note, 03 credit note, 09 protocol, 81 sales report), number, date, customer, settlement account, and the number of the entry it was posted with. For each line: code of the goods or service, quantity, unit price, value without VAT, the revenue account (e.g. 702, 703), the NRA VAT code and the VAT amount.
4. **Purchase invoices, with their lines.** The same, with the supplier and the purchase account (e.g. 302, 304).

   The invoice headers (type, number, date, party, tax base, VAT) are also in the VAT ledgers (`PRODAGBI.TXT`, `POKUPKI.TXT`). Their format is set by the NRA and is the same in every program. The invoice lines (goods, quantity, price), however, are not in the VAT ledgers.
5. **Payments.** Every cash and bank payment and every offset: number, date, payment method (01 cash, 02 offset, 03 non-cash), description and entry number. For each line: party, settlement account, debit or credit, and amount. They can be derived from the journal: entries on the cash and bank accounts (501–504) and offsets between settlement accounts.
6. **Goods and services.** Code, name, Combined Nomenclature code (CN, 8 digits; services 00000000), unit of measure and the matching unit from the NRA list. The codes must match those on the invoice lines.

#### 2.3 Once per client

Entered once and reused every month:
- **Company details:** EIK, name, VAT no., address, contact person; whether it is part of a group and, if so, the ultimate parent.
- **Bank accounts:** every IBAN, with the bank.
- **Beneficial owners** under the AML Act (ЗМИП): name and EGN; for a foreigner, the name in Latin letters, citizenship and country of residence.
- **Account mapping:** each account in the client's chart to an account in the NRA chart (360 accounts), with its type: active, passive or bifunctional (активно-пасивна).
- **VAT mapping:** each VAT rate or kind of transaction to an NRA code (e.g. 100211, tax base of taxable supplies at 20 %).
- **Units of measure:** our units to the NRA list.

The program builds the file's tax table and unit table itself, from the codes used.

### 3. On-demand file (D): inventory

It comes from the stock records (in our software or the client's). We need:
1. **Stock levels** by warehouse and item at the start and end of the period: warehouse, item code, stock type (10 materials, 20 finished products, 30 goods, 40 work in progress, 50 investment in inventory), unit, and the quantity, value and unit price at the start and at the end. Production sites and vehicles carrying goods in transit also count as warehouses.
2. **Stock movements** (the documents): number, date, NRA movement type (e.g. 10 purchase, 30 sale, 40 and 50 returns, 80 internal transfer, 110 and 120 stocktaking adjustments), document type and number (e.g. goods receipt note), and who entered it.
3. **Movement lines:** item code, quantity, unit, value, account and entry number.
4. **Items and units**, with the same codes as in the monthly file.
5. **Stock owners**, only if the warehouse holds goods owned by others (e.g. on consignment).

### 4. Annual file (A): fixed assets

It comes from the fixed-asset register (in our software or elsewhere). We need:
1. **Asset register:** inventory number, name, account (e.g. 202 buildings, 205 machinery, 206 vehicles), acquisition date and date put into service, supplier (name, EIK or VAT no., city, country).
2. **Accounting depreciation plan:** cost, useful life, method and rate, depreciation for the year, accumulated depreciation, book value at the start and at the end.
3. **Tax depreciation plan:** category, depreciable amount for tax, annual rate, number of months, tax depreciation for the year, accumulated tax depreciation, tax value at the end.
4. **Asset transactions during the year:** acquisition, sale, depreciation, internal transfer, scrapping, revaluation, impairment and others. For each: number, inventory number, type, date, amount, book value after it, entry number and, for purchases and sales, the party.

The supplier is required for every asset, including those acquired years ago.

### 5. Export format

- Excel or CSV, one row per record, without subtotals, page headers or merged cells. PDFs and print layouts won't work.
- Codes, not just names: account number, EIK or VAT no., item code.
- The same codes in every report.
- Amounts in euro with 2 decimals, reversals negative; for foreign-currency transactions, also the currency and the amount in that currency.
- The same entry number in the journal, invoices and payments.
- A sample export for one month, with invented or anonymised data, so we can build the automatic transfer (step 3).

### 6. Questions for the meeting

- [ ] Which clients must file, and from when?
- [ ] Does the journal show the party (EIK, VAT no., EGN or party code) on every line on a settlement account?
- [ ] Can every report be exported to Excel or CSV, one row per record?
- [ ] Is there a trial balance by party, per settlement account?
- [ ] Where are the lines of invoices and sales reports (item, quantity, price): in our software, or in the client's invoicing or till software?
- [ ] Does each invoice keep the number of the entry it was posted with?
- [ ] Is there a list of goods and services? Does it have CN codes?
- [ ] Who maps each client's accounts to the NRA chart?
- [ ] Which clients keep stock and fixed assets in our software, and which elsewhere?
- [ ] Which data will we enter by hand, and which must come automatically?
- [ ] Who will provide sample exports, and by when?
