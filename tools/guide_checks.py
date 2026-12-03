"""Regenerates the list of checks in docs/SAF-T-Guide.html from the validator sources.

Run from the repository root:  python tools/guide_checks.py
It reads every Error/Warning/Warn/Info("CODE", bg, en) and Add(Severity…, "CODE", bg, en) call in
src/SaftTransform.Core, adds the codes built at run time (EXTRA), and replaces the block between
<!-- CHECKS:BEGIN --> and <!-- CHECKS:END --> in the guide.
"""
import html
import io
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
CORE = ROOT / "src" / "SaftTransform.Core"
GUIDE = ROOT / "docs" / "SAF-T-Guide.html"

CALL = re.compile(r'\b(Error|Warning|Warn|Info)\(\s*"([A-Z][A-Z0-9]*(?:-[A-Za-z0-9]+)*)"\s*,')
# issues.Add(cond ? Severity.Warning : Severity.Info, "CODE", bg, en, …): the most severe level is shown.
ADD = re.compile(r'\bAdd\(\s*([^,"]*?\bSeverity\.\w+[^,"]*?),\s*"([A-Z][A-Z0-9]*(?:-[A-Za-z0-9]+)*)"\s*,')
SHEET = re.compile(r'SheetName\(\s*"([A-Za-z]+)"\s*\)')
RANK = {"Error": 0, "Warning": 1, "Warn": 1, "Info": 2}

FAMILIES = [
    ("IMP", "Четене на файла", "Reading the file"),
    ("REQ", "Задължителни полета", "Required fields"),
    ("HDR", "Заглавна част", "Header"),
    ("BANK", "Банкови сметки", "Bank accounts"),
    ("PARTY ADDR VAT", "Контрагенти и адреси", "Parties and addresses"),
    ("ACC GLA GL CAR", "Сметки, главна книга, кореспонденции", "Accounts, general ledger, corresponding accounts"),
    ("INV INVL", "Фактури и документи", "Invoices and documents"),
    ("PAY PAYL", "Плащания", "Payments"),
    ("TAX TT", "Данъци", "Taxes"),
    ("PRD CN UOM CUR", "Продукти, мерни единици, валута", "Products, units, currency"),
    ("PS MG MGL MT", "Наличности и складови движения", "Stock and stock movements"),
    ("AS AT", "Дълготрайни активи", "Fixed assets"),
    ("TOT", "Контролни суми", "Control totals"),
    ("PRE", "Попълнено автоматично", "Filled in automatically"),
    ("EXP", "Превръщане на XML в Excel", "Converting XML to Excel"),
    ("SA", "Счетоводен софтуер А: отчети", "Accounting software A: reports"),
    ("SA-B SA-Q", "Счетоводен софтуер А: месечен файл", "Accounting software A: monthly file"),
    ("WB", "Файлове за попълване", "Workbooks to fill in"),
    ("XML XSD", "Схема на НАП", "NRA schema"),
]

# Codes built at run time, so no call names them: one general row each.
EXTRA = {
    "SA-Q1 … SA-Q9": ("Warning", (
        "Непотвърдено (Qn): месечният файл зависи от правило, което още чака отговор от счетоводителите. "
        "Бележката казва какво правило е приложено и кои документи или сметки засяга. "
        "Въпросите са в docs/For_Confirmation.md.",
        "Not confirmed (Qn): the monthly file relies on a rule that still awaits the accountants' answer. "
        "The finding says which rule was applied and which documents or accounts it affects. "
        "The questions are in docs/For_Confirmation.md.")),
}


# Codes whose message is mostly placeholders get a general description instead.
OVERRIDES = {
    "PARTY-ID": ("Идентификатор на контрагент в грешен формат. Допустими: 10 + ЕИК, 11 + ДДС номер от ЕС, 12 + код извън ЕС, 13 + ЕГН/ЛНЧ, 14, 15 или 16 + код, или „0“ за неприложимата страна.",
                 "A party ID in the wrong format. Allowed: 10 + EIK, 11 + EU VAT number, 12 + non-EU code, 13 + EGN/LNC, 14, 15 or 16 + code, or \"0\" for the side that does not apply."),
    "PARTY-CHK": ("Идентификаторът е в допустим формат, но ЕИК или ДДС номерът в него е с невярна контролна цифра.",
                  "The ID has an allowed format, but the EIK or VAT number in it has a wrong check digit."),
    "IMP-FMT": ("Стойност, която не може да се прочете: дата, число или код в неочакван вид.",
                "A value that cannot be read: a date, number or code in an unexpected form."),
    "XSD": ("Файлът не отговаря на XSD схемата на НАП (v1.0.3). Показват се елементът, редът и причината.",
            "The file does not match the NRA XSD schema (v1.0.3). The element, line and reason are shown."),
    "XML": ("Файлът не е валиден XML: повреден файл, незатворен таг или грешна кодировка.",
            "The file is not well-formed XML: a damaged file, an unclosed tag or a wrong encoding."),
    "TOT-COUNT": ("Декларираният брой записи не съвпада с действителния. Проверява се за зареден XML файл; от Excel броят се изчислява.",
                  "The declared number of entries differs from the actual number. Checked for a loaded XML file; from Excel the count is calculated."),
    "TOT-DEBIT": ("Декларираната обща сума по дебит не съвпада със сбора на редовете (за зареден XML файл).",
                  "The declared total debit differs from the sum of the lines (for a loaded XML file)."),
    "TOT-CREDIT": ("Декларираната обща сума по кредит не съвпада със сбора на редовете (за зареден XML файл).",
                   "The declared total credit differs from the sum of the lines (for a loaded XML file)."),
    "EXP-LOSSY": ("При превръщане на XML в Excel: записи с няколко стойности (напр. адреси), от които в Excel се пренася само първата.",
                  "When converting XML to Excel: records with several values (e.g. addresses), of which only the first is carried to Excel."),
}


def sheet_names():
    text = (CORE / "Excel" / "Catalog.cs").read_text(encoding="utf-8")
    names = dict(re.findall(r'Key = "([A-Za-z]+)", Name = "([^"]+)"', text))
    for key, name in re.findall(r'\("([A-Za-z]+)", "([^"]+)", (?:true|false)\)', text):
        names.setdefault(key, name)
    for m in re.finditer(r'Key = (\w+), Name = sales \? "([^"]+)" : "([^"]+)"', text):
        var = m.group(1)
        pair = re.search(var + r' = sales \? "(\w+)" : "(\w+)"', text)
        if pair:
            names[pair.group(1)], names[pair.group(2)] = m.group(2), m.group(3)
    return names


def read_literal(src, i):
    """Reads one C# string literal (plain, $ interpolated or @ verbatim) starting at src[i]."""
    while src[i].isspace():
        i += 1
    interp = verbatim = False
    while src[i] in "$@":
        interp |= src[i] == "$"
        verbatim |= src[i] == "@"
        i += 1
    if src[i] != '"':
        return None, i
    i += 1
    out, depth, hole = [], 0, []
    while True:
        c = src[i]
        if depth == 0:
            if c == '"':
                if verbatim and src[i + 1] == '"':
                    out.append('"'); i += 2; continue
                return "".join(out), i + 1
            if c == "\\" and not verbatim:
                out.append({"n": " ", "t": " ", '"': '"', "\\": "\\"}.get(src[i + 1], src[i + 1])); i += 2; continue
            if interp and c == "{":
                if src[i + 1] == "{":
                    out.append("{"); i += 2; continue
                depth, hole = 1, []; i += 1; continue
            if interp and c == "}" and src[i + 1] == "}":
                out.append("}"); i += 2; continue
            out.append(c); i += 1
        else:
            if c == '"' or (c in "$@" and src[i + 1] in '"$@'):
                lit, i = read_literal(src, i)
                hole.append('"' + (lit or "") + '"'); continue
            if c == "{":
                depth += 1
            elif c == "}":
                depth -= 1
                if depth == 0:
                    out.append("\x00" + "".join(hole) + "\x01"); i += 1; continue
            hole.append(c); i += 1


def show(text, names):
    def hole(m):
        expr = m.group(1)
        s = SHEET.search(expr)
        if s and expr.strip().startswith("SheetName"):
            return names.get(s.group(1), s.group(1))
        return "…"
    text = re.sub("\x00([^\x01]*)\x01", hole, text)
    return re.sub(r"\s+", " ", text).strip()


def calls(src):
    """(severity, code, index after the code) of each call that raises an issue."""
    for m in CALL.finditer(src):
        yield m.group(1), m.group(2), m.end()
    for m in ADD.finditer(src):
        levels = re.findall(r"Severity\.(Error|Warning|Info)\b", m.group(1))
        if levels:
            yield min(levels, key=RANK.get), m.group(2), m.end()


def collect():
    names = sheet_names()
    found = {}
    for path in sorted(CORE.rglob("*.cs")):
        src = path.read_text(encoding="utf-8")
        for sev, code, end in calls(src):
            bg, j = read_literal(src, end)
            if bg is None:
                continue
            if src[j:].lstrip().startswith(","):
                j = src.index(",", j) + 1
                en, _ = read_literal(src, j)
            else:
                en = None
            if en is None:
                continue
            item = found.setdefault(code, {"sev": sev, "msgs": [OVERRIDES[code]] if code in OVERRIDES else []})
            if RANK[sev] < RANK[item["sev"]]:
                item["sev"] = sev
            pair = (show(bg, names), show(en, names))
            if code not in OVERRIDES and pair not in item["msgs"]:
                item["msgs"].append(pair)
    for code, (sev, pair) in EXTRA.items():
        found[code] = {"sev": sev, "msgs": [pair]}
    return found


def family(code):
    """The first two parts of the code (SA-B) decide before the first (SA); unknown codes go to the last family."""
    two = re.match(r"[A-Z]+-[A-Z]+", code)
    for key in ([two.group(0)] if two else []) + [code.split("-")[0]]:
        for i, (prefixes, _, _) in enumerate(FAMILIES):
            if key in prefixes.split():
                return i
    return len(FAMILIES) - 1


def render(found):
    sev_text = {0: ("Грешка", "Error", "e"), 1: ("Предупреждение", "Warning", "w"), 2: ("Информация", "Info", "i")}
    rows = []
    groups = {}
    for code in found:
        groups.setdefault(family(code), []).append(code)
    for idx in sorted(groups):
        _, fbg, fen = FAMILIES[idx]
        rows.append(f'<tr class="grp"><th colspan="3"><span lang="bg">{fbg}</span><span lang="en">{fen}</span></th></tr>')
        for code in sorted(groups[idx]):
            item = found[code]
            sbg, sen, cls = sev_text[RANK[item["sev"]]]
            msgs = item["msgs"][:2]
            bg = "<br>".join(html.escape(b) for b, _ in msgs)
            en = "<br>".join(html.escape(e) for _, e in msgs)
            more = len(item["msgs"]) - len(msgs)
            if more > 0:
                bg += f' <span class="more">(+{more})</span>'
                en += f' <span class="more">(+{more})</span>'
            rows.append(
                f'<tr><td><code>{code}</code></td><td><span class="sev {cls}"><span lang="bg">{sbg}</span><span lang="en">{sen}</span></span></td>'
                f'<td><span lang="bg">{bg}</span><span lang="en">{en}</span></td></tr>')
    return "\n".join(rows)


def main():
    found = collect()
    block = render(found)
    text = GUIDE.read_text(encoding="utf-8")
    begin, end = "<!-- CHECKS:BEGIN -->", "<!-- CHECKS:END -->"
    a, b = text.index(begin) + len(begin), text.index(end)
    text = text[:a] + "\n" + block + "\n" + text[b:]
    text = re.sub(r'data-checks-count="\d+"', f'data-checks-count="{len(found)}"', text)
    GUIDE.write_text(text, encoding="utf-8", newline="\n")
    print(f"{len(found)} checks written to {GUIDE.relative_to(ROOT)}")


if __name__ == "__main__":
    if "--list" in sys.argv:
        for code, item in sorted(collect().items()):
            print(code, item["sev"], "|", item["msgs"][0][1][:110])
    else:
        main()
