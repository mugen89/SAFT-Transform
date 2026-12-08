# SAF-T: въпроси за потвърждение / Questions for confirmation

Работен документ за срещата със счетоводителите, 03.12.2026, допълнен на 08.12.2026. Отнася се за отчетите от счетоводната програма (шест отчета, образец за януари 2026), от които SAF-T Transform 1.1 съставя месечния файл (M).
A working document for the meeting with the accountants, 3 December 2026, updated 8 December 2026. [English version below](#english).

Допълненията от 08.12.2026 (бележките „Още“ и въпроси Q11–Q12) идват от сравнение с по-ранно преобразуване на същия месец, направено от друг доставчик.
The additions of 8 December 2026 (the "Also" notes and questions Q11–Q12) come from a comparison with an earlier conversion of the same month by another provider.

## Български

Докато въпросът не е потвърден, програмата прилага правилото, описано тук, и отбелязва всеки месечен файл, който зависи от него. Липсващите данни (адреси, продукти, количества) са в отделен списък: [Missing_Information.md](Missing_Information.md).

### Как програмата показва непотвърденото
- **„Месечен файл“:** предупреждение `SA-Q1` … `SA-Q9` „Непотвърдено (Qn — …)“. То казва какво правило е приложено и кои документи или сметки засяга.
- **„Съпоставяне“ › „Колони на дневниците“:** колоната „Потвърждение“ показва „Непотвърдено (Q1)“ при колона 23. Отбелязването изчезва, ако за клиента е зададен собствен код.
- **„Клиенти“:** опцията „Количество 1, когато липсва“ напомня, че Q3 е отворен.
- **„Прието“** по такова предупреждение го оставя като информация за този клиент. Това е за случая, в който въпросът е изяснен за конкретния клиент.
- Когато въпросът получи отговор, правилото се потвърждава или променя в програмата. Предупреждението тогава изчезва за всички клиенти.

### Обобщение

| № | Въпрос | Какво прави програмата сега | Къде се вижда |
|---|---|---|---|
| Q1 | Колона 23 на дневника за продажби и кодовете на всички колони | Колона 23 → код 100218; останалите колони — по таблицата в Q1 | `SA-Q1`, „Колони на дневниците“ |
| Q2 | Протоколи: сметки на фактурата и на редовете; протоколи без ДДС | Фактура по разчетната сметка на контрагента; редовете — по сметката от негова фактура със същата основа | `SA-Q2` |
| Q3 | Откъде да идват количествата и единичните цени | При включена опция: количество 1, цена = стойността | `SA-Q3`, „Клиенти“ |
| Q4 | Контрагенти без ЕИК, ЕГН или ДДС номер | Вътрешен код 14 + държава + код в програмата (15 + код без държава) | `SA-Q4` |
| Q5 | Подсметки на 601, 602, 606 и 609 | Отделни сметки; сметката по НАП — по ключови думи в името | `SA-Q5` |
| Q6 | Валутни сметки | „Колич.“ се чете като сумата във валута | `SA-Q6` |
| Q7 | Банкови такси в статии за плащане | Остават само в главната книга | `SA-Q7` |
| Q8 | ДДС по сметка 4536 (отложен данъчен кредит) | Фактура се подава, когато документът е в дневника за покупки | `SA-Q8` |
| Q9 | Сметка 489 | Няма такава сметка при НАП; съпоставя се ръчно | `SA-Q9` |
| Q10 | Името на програмата и окончателният набор отчети | „Счетоводен софтуер А“; шестте отчета от образеца | — |
| Q11 | Банкови сметки на фирмата | IBAN-ите от имената на сметките от група 50; грешните не се вземат | `SA-X-IBAN`, `SA-B-IBAN` |
| Q12 | Данък върху разходите и данък при източника | 000 / 000000 на всеки ред на главната книга | — |

### Q1. Колона 23 и кодовете на колоните на дневниците
**Защо е важно.** Дневниците по ДДС дават сумите по номерата на колоните на НАП. Във файла SAF-T всеки ред на фактура трябва да има данъчен код от номенклатурата на НАП. Програмата превежда всяка колона в код по таблицата по-долу. Таблицата е нашият прочит на формата и не е потвърдена.

**Сега.** Колона 23 (доставки по чл. 69, ал. 2 — място на изпълнение извън страната) → **100218**. Това е най-несигурното съответствие. Кодът може да се смени за отделен клиент в „Съпоставяне“ › „Колони на дневниците“, а за отделен документ — с решение в „Месечен файл“.

**Нужно.** Потвърдете или поправете кода на колона 23 и отбележете таблицата.

| Дневник | Колона | Съдържание | Код | Вярно? |
|---|---|---|---|---|
| Продажби | 11 / 12 | ДО и ДДС на облагаемите доставки 20 % | 100211 | ☐ |
| Продажби | 13 / 15 | ДО на ВОП | 100212 | ☐ |
| Продажби | 14 / 15 | ДО на получените доставки по чл. 82, ал. 2–6 | 100226 | ☐ |
| Продажби | 16 | ДДС за доставки за лични нужди (само ДДС) | 100223 | ☐ |
| Продажби | 17 / 18 | ДО и ДДС на облагаемите доставки 9 % | 100213 | ☐ |
| Продажби | 19 | ДО на доставките 0 % по глава трета | 100214 | ☐ |
| Продажби | 20 | ДО на ВОД | 100215 | ☐ |
| Продажби | 21 | ДО на доставките по чл. 140, 146 и 173 | 100216 | ☐ |
| Продажби | 22 | ДО на услугите по чл. 21, ал. 2 с място на изпълнение в друга държава членка | 100217 | ☐ |
| Продажби | **23** | **ДО на доставките по чл. 69, ал. 2 (място на изпълнение извън страната)** | **100218** | ☐ |
| Продажби | 24 | ДО на освободените доставки и освободените ВОП | 100219 | ☐ |
| Продажби | 25 | ДО на доставките като посредник в тристранни операции | 100225 | ☐ |
| Покупки | 9 | ДО и ДДС на получените доставки без право на данъчен кредит | 100330 | ☐ |
| Покупки | 10 / 11 | ДО и ДДС с право на пълен данъчен кредит | 100331 | ☐ |
| Покупки | 12 / 13 | ДО и ДДС с право на частичен данъчен кредит | 100332 | ☐ |
| Покупки | 14 | Годишна корекция по чл. 73, ал. 8 (само ДДС) | 100242 | ☐ |
| Покупки | 15 | ДО при придобиване от посредник в тристранна операция | 100344 | ☐ |

**Още (08.12.2026).** По-ранното преобразуване подава колона 23 с код 100219 (освободени доставки), а не със 100218. Тестовата е-услуга на НАП не проверява данъчните кодове, така че това не доказва нито едното, нито другото. Моля, посочете кой код е верен.

**Отговор:**

### Q2. Протоколи
**Какво виждаме.** Протоколите (напр. по чл. 117 за услуги от ЕС) и митническите декларации са осчетоводени само със записвания по ДДС. В статията няма ред с основа, т.е. няма приход или разход, от който да вземем сметката на редовете.

**Сега.**
- Сметката на фактурата е разчетната сметка на контрагента (401, 411 …).
- Сметката на редовете е базовата сметка от фактурата на същия контрагент със същата основа, най-близката по дата. Ако няма такава — сметката, която контрагентът ползва най-често. Ако няма и нея — 4531 или 4532.
- Някои протоколи имат основа, но нямат ДДС в дневника. За тях програмата иска данъчния код на документа като решение (бележка `SA-B-NOVAT`).

**Нужно.**
1. Кои сметки да показва фактурата за протокол?
2. Кой данъчен код за протоколите без ДДС и защо са без ДДС?

**Още (08.12.2026).** По-ранното преобразуване:
- подава протоколите от дневника за продажби с блока на доставчика (SupplierInfo). Бележката на НАП S.I.3 казва, че фактура, свързана с покупка, е със SupplierInfo. Програмата сега подава доставчика в блока на клиента (CustomerInfo), със сметката му на доставчик (401);
- осчетоводява редовете на протоколите по 4532 (от дневника за продажби) и по 4531 (от дневника за покупки), с продукт „0“;
- подава протоколите без ДДС с кода на колоната и ДДС 0.

3. С кой блок да е контрагентът на протокол от дневника за продажби: клиент (CustomerInfo) или доставчик (SupplierInfo)?
4. По коя сметка да са редовете на протокола: 4531/4532 или сметката на разхода?

**Отговор:**

### Q3. Количества и единични цени
**Какво виждаме.** Нито един от отчетите няма количество и единична цена за редовете на фактурите. SAF-T ги изисква за всеки ред. В хронологията „Колич.“ е попълнено само по някои сметки, а по валутните сметки там е сумата във валута (Q6).

**Сега**, по ред на предимство:
1. от файла „Редове на фактурите“, ако е попълнен;
2. от „Колич.“, ако сметката е отбелязана като количествена;
3. при опция „Количество 1, когато липсва“ (в „Клиенти“): количество 1 и единична цена = стойността, включително при продукт „0“;
4. иначе — грешка във файла.

**Нужно.**
1. Откъде да идват количествата и цените: програмата за фактуриране, касовият апарат или ръчно?
2. Приемливо ли е „1 × стойността“ за услуги?
3. Приемливо ли е „1 × стойността“ за редове с продукт „0“ (разходи)?

За стоки НАП очаква реалните количества.

**Още (08.12.2026).** По-ранното преобразуване слага количество 1 и мярка „бройка“ (H87) на всички редове, само за проба. За стоки се очакват истинските количества и мерни единици (литър, килограм, бройка). Кодът по КН на всяка стока трябва да идва от документите на доставчика или от митническата декларация.

**Отговор:**

### Q4. Контрагенти без ЕИК, ЕГН или ДДС номер
**Какво виждаме.**
- Програмата слага заместител за контрагент без номер: 999999999999999 + собствения си код на контрагента. В хронологията това число губи последните си цифри.
- Срещат се и ръчно въведени номера като „1111111111“.

**Сега.**
- Такъв контрагент се подава с вътрешен код: 14 + държава + кода му в програмата, или 15 + кода, ако държавата не е известна.
- „1111111111“ и подобни не се ползват като идентификатор; контрагентът се разпознава по името.
- Код може да се зададе ръчно за всеки контрагент в „Съпоставяне“ › „Контрагенти“.

**Нужно.**
1. Приемлив ли е вътрешният код?
2. Има ли данни за тези лица (ЕГН на физическите лица, данъчен номер на чуждестранните), които да въведем?

**Още (08.12.2026).** Когато контрагентът няма код в програмата, вътрешният код е по номера на записа в базата на SAF-T Transform (15P…). Друга база би дала друг код. По-ранното преобразуване ползва 15 + кода в програмата, допълнен с нули до 5 цифри, а без код — 15 + сметката и подсметката. Кодът на един контрагент трябва да е един и същ във всички месеци.

3. Кой вид вътрешен код предпочитате: по кода в програмата или по сметка и подсметка?

**Отговор:**

### Q5. Подсметки на 601, 602, 606 и 609
**Какво виждаме.** В сметкоплана на НАП тези групи са само с петцифрени сметки (60201 … 60212). Клиентите водят разходите по подсметки, напр. 602/1 „Счетоводни услуги“.

**Сега.**
- Всяка подсметка е отделна сметка във файла.
- Сметката по НАП се избира по ключови думи в името: „наем“ → 60202, „транспорт“ → 60203, „счетоводни“ → 60206, „командировки“ → 60901 …
- Без ключова дума се избира „други“: 60212, 60105, 60605 или 60909.
- Предложението се потвърждава за всяка сметка в „Съпоставяне“ › „Сметки“ (колона „Потвърдена“).

**Нужно.**
1. Правилен ли е подходът?
2. Или за всеки клиент да има твърдо съответствие по номер на подсметка?

**Още (08.12.2026).** За един клиент счетоводителят е потвърдил за две подсметки друга сметка от предложената по ключова дума: комисионни → 60212 „Други“ вместо 60208, хотел → 60909 „Други“ вместо 60901 „Командировки“. Сметка, чийто номер го има в сметкоплана на НАП с друго значение, също се предлага по номер (напр. собствена 262 за дългосрочни заеми, а при НАП 262 са провизии). Затова всяко предложение се потвърждава за клиента.

**Отговор:**

### Q6. Валутни сметки
**Какво виждаме.** По валутните сметки „Колич.“ в хронологията е сумата във валута (в образеца — USD), а не количество. В образеца това са 304, 401, 411, 504, 509 и 702.

**Сега.**
- Програмата разпознава валутните сметки по курса (сума ÷ „Колич.“).
- За тези редове подава валутата и сумата във валута. Валутата е от „Мярка“ или от сметката.
- Редовете с „Колич.“ = сумата се смятат за редове в евро.

**Нужно.**
1. Винаги ли „Колич.“ по тези сметки е сумата във валута?
2. Какво се пише в „Мярка“ при валутните редове?
3. Има ли валутни сметки, по които се водят и количества (напр. стоки)?

**Отговор:**

### Q7. Банкови такси в статии за плащане
**Какво виждаме.** В статиите по банкови извлечения освен плащанията към клиенти и доставчици има и редове с разходи, напр. банкови такси.

**Сега.** Плащане във файла имат само редовете с клиенти и доставчици. Разходните редове остават само в главната книга.

**Нужно.** Трябва ли таксите да са отделни редове на плащането (без контрагент)?

**Отговор:**

### Q8. ДДС по сметка 4536
**Какво виждаме.** Някои покупки са осчетоводени с ДДС по 4536 (данъчен кредит, който се ползва по-късно) и не са в дневника за покупки за месеца.

**Сега.** Те са само в главната книга. Фактурата се подава в SAF-T в месеца, в който документът влезе в дневника за покупки.

**Нужно.**
1. В кой месец да е фактурата в SAF-T: при осчетоводяване или при ползване на данъчния кредит?
2. С какъв данъчен код?

**Отговор:**

### Q9. Сметка 489
**Какво виждаме.** В образеца се ползва сметка 489, а в сметкоплана на НАП няма 489. Най-близки са 498 „Други дебитори“ и 499 „Други кредитори“.

**Сега.** Програмата не може да я съпостави сама. Сметката по НАП се избира ръчно в „Съпоставяне“ › „Сметки“ и остава отбелязана, докато не бъде потвърдена.

**Нужно.** Какво се води по 489 и коя сметка по НАП да е?

**Отговор:**

### Q10. Името на програмата и окончателният набор отчети
**Сега.** Програмата е наречена „Счетоводен софтуер А“. Разпознават се шестте отчета от образеца:
- сметкоплан (списък или индивидуален);
- аналитична оборотна ведомост;
- хронология;
- дневник продажби;
- дневник покупки.

**Нужно.**
1. Как се казва програмата?
2. Това ли ще е наборът за всеки клиент и всеки месец?
3. Индивидуалният сметкоплан или списъкът? В списъка имената са съкратени до 20 знака.
4. Може ли програмата да експортира и:
   - списъка на контрагентите с адресите;
   - номенклатурата на стоките и услугите;
   - редовете на фактурите?

   Това би премахнало повечето ръчно попълване (вижте [Missing_Information.md](Missing_Information.md)).

**Отговор:**

### Q11. Банкови сметки на фирмата
**Какво виждаме.** Банковите сметки в сметкоплана са наречени с IBAN-а си, често слепен с валутата („EURBG…“). В образеца има IBAN-и с грешни контролни цифри, един и същ IBAN в имената на две сметки и сметки само в сметкоплана, без движение.

**Сега.**
- IBAN-ите от имената на сметките от група 50 се добавят към данните на фирмата при първия импорт.
- IBAN с грешни контролни цифри не се взема (бележка `SA-X-IBAN`).
- IBAN от имената, който липсва в „Клиенти“ › „Банкови сметки“, е бележка `SA-B-IBAN`. За закрита сметка бележката се приема.

**Нужно.**
1. Кои сметки са открити към края на месеца? По-ранното преобразуване се позовава на ЧЗВ III.6: подават се всички открити платежни сметки, и тези без движение.
2. Кои са верните IBAN-и на сметките с грешка?

**Отговор:**

### Q12. Данък върху разходите и данък при източника
**Какво виждаме.** Всеки ред на главната книга има данъчен тип и код. Според ЧЗВ (с. 51–56, 95–96) истински кодове са нужни само за тип 600 (данък върху разходите) и 700 (данък при източника); иначе 000 / 000000.

**Сега.** Програмата пише 000 / 000000 на всеки ред.

**Нужно.** Има ли клиенти с данък върху разходите или с данък при източника? По кои сметки се водят, за да получат редовете им тип 600 или 700?

**Отговор:**

---

## English

Until a question is confirmed, the program applies the rule described here and flags every monthly file that depends on it. The missing data (addresses, products, quantities) is listed separately: [Missing_Information.md](Missing_Information.md).

### How the program shows what is not confirmed
- **"Monthly file":** a warning `SA-Q1` … `SA-Q9` "Not confirmed (Qn — …)". It says which rule was applied and which documents or accounts it affects.
- **"Mapping" › "Ledger columns":** the "Confirmation" column shows "Not confirmed (Q1)" for column 23. The flag goes away when the client has its own code for the column.
- **"Clients":** the option "Quantity 1 when unknown" notes that Q3 is open.
- **"Acknowledge"** on such a warning keeps it as information for this client. Use it when the question has been settled for that client.
- When a question is answered, the rule is confirmed or changed in the program. The warning then disappears for every client.

### Summary

| No. | Question | What the program does now | Where it shows |
|---|---|---|---|
| Q1 | Sales ledger column 23 and the codes of all columns | Column 23 → code 100218; the other columns as in the table under Q1 | `SA-Q1`, "Ledger columns" |
| Q2 | Protocols: accounts of the invoice and of its lines; protocols without VAT | Invoice on the party's settlement account; lines on the account of the party's invoice with the same base | `SA-Q2` |
| Q3 | Where quantities and unit prices come from | With the option on: quantity 1, price = amount | `SA-Q3`, "Clients" |
| Q4 | Parties without an EIK, EGN or VAT number | Internal ID 14 + country + program code (15 + code without a country) | `SA-Q4` |
| Q5 | Sub-accounts of 601, 602, 606 and 609 | Separate accounts; NRA account chosen by keywords in the name | `SA-Q5` |
| Q6 | Currency accounts | "Колич." is read as the foreign-currency amount | `SA-Q6` |
| Q7 | Bank fees inside payment articles | They stay in the general ledger only | `SA-Q7` |
| Q8 | VAT on account 4536 (deferred tax credit) | The invoice is reported when the document is in the purchase ledger | `SA-Q8` |
| Q9 | Account 489 | No such NRA account; mapped by hand | `SA-Q9` |
| Q10 | The program's name and the final export set | "Accounting software A"; the six reports of the sample | — |
| Q11 | The company's bank accounts | IBANs from the names of the group 50 accounts; wrong ones are not taken | `SA-X-IBAN`, `SA-B-IBAN` |
| Q12 | Tax on expenses and withholding tax | 000 / 000000 on every general ledger line | — |

### Q1. Column 23 and the tax codes of the ledger columns
**Why it matters.** The VAT ledgers give amounts by NRA column number. In the SAF-T file every invoice line needs a tax code from the NRA nomenclature. The program translates each column into a code using the table below. The table is our reading of the format and is not confirmed.

**Now.** Column 23 (supplies under art. 69(2), place of supply outside Bulgaria) → **100218**. This is the least certain mapping. A client can get another code under "Mapping" › "Ledger columns", and a single document through a decision in "Monthly file".

**Needed.** Confirm or correct the code of column 23, and tick the table.

| Ledger | Column | Contents | Code | Correct? |
|---|---|---|---|---|
| Sales | 11 / 12 | Base and VAT of taxable supplies at 20 % | 100211 | ☐ |
| Sales | 13 / 15 | Base of intra-Community acquisitions | 100212 | ☐ |
| Sales | 14 / 15 | Base of supplies received under art. 82(2)–(6) | 100226 | ☐ |
| Sales | 16 | VAT on supplies for personal needs (VAT only) | 100223 | ☐ |
| Sales | 17 / 18 | Base and VAT of taxable supplies at 9 % | 100213 | ☐ |
| Sales | 19 | Base of supplies at 0 % under chapter 3 | 100214 | ☐ |
| Sales | 20 | Base of intra-Community supplies | 100215 | ☐ |
| Sales | 21 | Base of supplies under art. 140, 146 and 173 | 100216 | ☐ |
| Sales | 22 | Base of services under art. 21(2) supplied in another member state | 100217 | ☐ |
| Sales | **23** | **Base of supplies under art. 69(2) (place of supply outside Bulgaria)** | **100218** | ☐ |
| Sales | 24 | Base of exempt supplies and exempt acquisitions | 100219 | ☐ |
| Sales | 25 | Base of supplies as an intermediary in triangular transactions | 100225 | ☐ |
| Purchases | 9 | Base and VAT of purchases without a tax credit | 100330 | ☐ |
| Purchases | 10 / 11 | Base and VAT with a full tax credit | 100331 | ☐ |
| Purchases | 12 / 13 | Base and VAT with a partial tax credit | 100332 | ☐ |
| Purchases | 14 | Annual adjustment under art. 73(8) (VAT only) | 100242 | ☐ |
| Purchases | 15 | Acquisition from an intermediary in a triangular transaction | 100344 | ☐ |

**Also (8 Dec 2026).** The earlier conversion reports column 23 with code 100219 (exempt supplies), not 100218. The NRA's test e-service does not check tax codes, so this proves neither. Please say which code is right.

**Answer:**

### Q2. Protocols
**What we see.** Protocols (e.g. under art. 117 for services from the EU) and customs declarations are posted with VAT entries only. The article has no base line, that is no revenue or expense, to take the line account from.

**Now.**
- The invoice account is the party's settlement account (401, 411 …).
- The line account is the base account of the same party's invoice with the same base, nearest in date. Failing that, it is the account the party uses most, and failing that, 4531 or 4532.
- Some protocols have a base but no VAT in the ledger. For those the program asks for the document's tax code as a decision (finding `SA-B-NOVAT`).

**Needed.**
1. Which accounts should the invoice of a protocol show?
2. Which tax code applies to protocols without VAT, and why do they have no VAT?

**Also (8 Dec 2026).** The earlier conversion:
- reports the protocols of the sales ledger with the supplier's block (SupplierInfo). The NRA note S.I.3 says an invoice related to a purchase takes SupplierInfo. The program now puts the supplier in the customer's block (CustomerInfo), with its supplier account (401);
- posts the protocol lines to 4532 (sales ledger) and 4531 (purchase ledger), with product "0";
- reports the protocols without VAT with the column's code and VAT 0.

3. Which block should the party of a sales-ledger protocol have: the customer's (CustomerInfo) or the supplier's (SupplierInfo)?
4. Which account should the protocol lines use: 4531/4532 or the expense account?

**Answer:**

### Q3. Quantities and unit prices
**What we see.** None of the reports has a quantity or unit price for the invoice lines, and SAF-T requires both on every line. In the journal "Колич." is filled on some accounts only, and on currency accounts it holds the foreign-currency amount (Q6).

**Now**, in order of preference:
1. from the "Invoice lines" workbook, when it is filled in;
2. from "Колич.", when the account is marked as holding quantities;
3. with the option "Quantity 1 when unknown" (under "Clients"): quantity 1 and unit price = amount, also with product "0";
4. otherwise the file gets an error.

**Needed.**
1. Where should quantities and prices come from: the invoicing program, the till, or entered by hand?
2. Is "1 × amount" acceptable for services?
3. Is "1 × amount" acceptable for lines with product "0" (expenses)?

For goods the NRA expects the real quantities.

**Also (8 Dec 2026).** The earlier conversion puts quantity 1 and unit "piece" (H87) on every line, as a trial only. Goods need the real quantities and units (litre, kilogram, piece). The CN code of each item should come from the supplier's documents or the customs declaration.

**Answer:**

### Q4. Parties without an EIK, EGN or VAT number
**What we see.**
- For a party without a number, the program uses a placeholder: 999999999999999 + its own party code. In the journal this number loses its last digits.
- Numbers typed by hand, such as "1111111111", also occur.

**Now.**
- Such a party is reported with an internal ID: 14 + country + its code in the program, or 15 + the code when the country is unknown.
- "1111111111" and the like are never used as an identifier; the party is recognised by its name.
- An ID can be set by hand for each party under "Mapping" › "Parties".

**Needed.**
1. Is the internal ID acceptable?
2. Is there data on these parties (EGN of individuals, tax number of foreign parties) that we should enter?

**Also (8 Dec 2026).** When a party has no code in the program, the internal ID uses its record number in the SAF-T Transform database (15P…). Another database would give another ID. The earlier conversion uses 15 + the program's code padded with zeros to 5 digits, and without a code 15 + the account and sub-account. A party's ID must stay the same in every month.

3. Which kind of internal ID do you prefer: from the program's code, or from the account and sub-account?

**Answer:**

### Q5. Sub-accounts of 601, 602, 606 and 609
**What we see.** In the NRA chart these groups have five-digit accounts only (60201 … 60212). Clients keep their expenses on sub-accounts, e.g. 602/1 "Счетоводни услуги" (accounting services).

**Now.**
- Each sub-account is a separate account in the file.
- The NRA account is chosen by keywords in the name: "наем" (rent) → 60202, "транспорт" → 60203, "счетоводни" (accounting) → 60206, "командировки" (travel) → 60901 …
- Without a keyword, the group's "other" account is used: 60212, 60105, 60605 or 60909.
- Each suggestion is confirmed per account under "Mapping" › "Accounts" (column "Confirmed").

**Needed.**
1. Is this approach right?
2. Or should each client have a fixed mapping by sub-account number?

**Also (8 Dec 2026).** For one client the accountant confirmed another account than the keyword suggestion for two sub-accounts: commissions → 60212 "Other" instead of 60208, hotel → 60909 "Other" instead of 60901 "Business trips". An account whose number exists in the NRA chart with another meaning is also suggested by its number (e.g. an own 262 for long-term loans, while the NRA's 262 is provisions). That is why every suggestion is confirmed per client.

**Answer:**

### Q6. Currency accounts
**What we see.** On currency accounts, "Колич." in the journal is the amount in the foreign currency (USD in the sample), not a quantity. In the sample these are 304, 401, 411, 504, 509 and 702.

**Now.**
- The program recognises currency accounts by the rate (amount ÷ "Колич.").
- For those lines it reports the currency and the foreign-currency amount. The currency comes from "Мярка" or from the account.
- Lines where "Колич." equals the amount are treated as euro lines.

**Needed.**
1. Is "Колич." on these accounts always the foreign-currency amount?
2. What is written in "Мярка" on currency lines?
3. Are there currency accounts that also hold quantities (e.g. goods)?

**Answer:**

### Q7. Bank fees inside payment articles
**What we see.** Articles for bank statements hold the payments to customers and suppliers, and also expense lines such as bank fees.

**Now.** Only the customer and supplier lines become payment lines in the file. The expense lines stay in the general ledger only.

**Needed.** Should the fees be separate payment lines (without a party)?

**Answer:**

### Q8. VAT on account 4536
**What we see.** Some purchases are posted with VAT on 4536 (a tax credit used later) and are not in the month's purchase ledger.

**Now.** They appear in the general ledger only. The invoice is reported in SAF-T in the month the document enters the purchase ledger.

**Needed.**
1. In which month should the invoice be in SAF-T: when it is posted, or when the tax credit is used?
2. With which tax code?

**Answer:**

### Q9. Account 489
**What we see.** The sample uses account 489, but the NRA chart has no 489. The nearest accounts are 498 "Други дебитори" (other debtors) and 499 "Други кредитори" (other creditors).

**Now.** The program cannot map it by itself. The NRA account is chosen by hand under "Mapping" › "Accounts" and stays flagged until it is confirmed.

**Needed.** What is kept on 489, and which NRA account should it be?

**Answer:**

### Q10. The program's name and the final export set
**Now.** The program is called "Accounting software A". It recognises the six reports of the sample:
- chart of accounts (flat list or individual);
- analytical trial balance;
- journal (Хронология);
- sales ledger;
- purchase ledger.

**Needed.**
1. What is the program's name?
2. Will this be the set for every client and every month?
3. The individual chart or the flat list? The list cuts names at 20 characters.
4. Can the program also export:
   - the list of parties with their addresses;
   - the goods and services list;
   - the invoice lines?

   That would remove most of the manual filling (see [Missing_Information.md](Missing_Information.md)).

**Answer:**

### Q11. The company's bank accounts
**What we see.** The bank accounts in the chart are named after their IBAN, often glued to the currency ("EURBG…"). The sample has IBANs with wrong check digits, the same IBAN in the names of two accounts, and accounts that are only in the chart, without movement.

**Now.**
- The IBANs in the names of the group 50 accounts are added to the company's data on the first import.
- An IBAN with wrong check digits is not taken (finding `SA-X-IBAN`).
- An IBAN from the names that "Clients" › "Bank accounts" lacks is finding `SA-B-IBAN`. For a closed account, acknowledge the finding.

**Needed.**
1. Which accounts are open at the end of the month? The earlier conversion cites FAQ III.6: every open payment account is reported, including those without movement.
2. What are the right IBANs of the accounts with an error?

**Answer:**

### Q12. Tax on expenses and withholding tax
**What we see.** Every general ledger line has a tax type and code. Per the FAQ (pp. 51–56, 95–96), real codes are needed only for type 600 (tax on expenses) and 700 (withholding tax); otherwise 000 / 000000.

**Now.** The program writes 000 / 000000 on every line.

**Needed.** Do any clients have tax on expenses or withholding tax? On which accounts are they kept, so that their lines get type 600 or 700?

**Answer:**
