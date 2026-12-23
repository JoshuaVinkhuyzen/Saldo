"""Writes the made-up spreadsheets the import's tests read (ExcelImportTests).

    python make-fixtures.py           # household.xlsx, written part by part below
    python make-fixtures.py --xls     # and household.xls, the same saved as Excel 97-2003 by LibreOffice

The .xlsx is written by hand so each cell is exactly what the tests expect: a sheet of notes before
the data sheet, a title row (merged) and a blank row above the column names, dates as Excel serial
numbers with a date style (one without it, one typed as text), amounts as numbers (one as text with a
decimal comma), formulas with their cached values, and a totals row without a date. LibreOffice runs
headless on a profile of its own, so it never touches anyone's open LibreOffice.
"""
import os
import subprocess
import sys
import tempfile
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))

# (a serial date or text, its style, what, category, amount or text)
ROWS = [
    (46023, 1, 'Pay', 'Salary', 3100),                                # 2026-01-01
    (46027, 1, 'Supermarket', 'Groceries', -54.37),                   # 2026-01-05
    (46034, 0, 'Bakery (a serial date without a date style)', 'Groceries', -4.1),  # 2026-01-12
    ('20-01-2026', None, 'Train (a date and an amount typed as text)', 'Travel', '-12,50'),
    (46045, 1, 'Refund', 'Travel', 20),                               # 2026-01-23
]

CONTENT_TYPES = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
<Default Extension="xml" ContentType="application/xml"/>
<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
<Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
<Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>
</Types>"""

RELS = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
</Relationships>"""

WORKBOOK = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
<sheets><sheet name="Notes" sheetId="1" r:id="rId1"/><sheet name="2026" sheetId="2" r:id="rId2"/></sheets>
</workbook>"""

WORKBOOK_RELS = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
<Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
<Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>
</Relationships>"""

# Style 0 is general; style 1 a date (built-in format 14).
STYLES = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
<fonts count="1"><font><sz val="11"/><name val="Calibri"/></font></fonts>
<fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
<borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
<cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs>
</styleSheet>"""


def esc(text):
    return text.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')


class Strings:
    def __init__(self):
        self.items = []

    def cell(self, ref, text):
        if text not in self.items:
            self.items.append(text)
        return f'<c r="{ref}" t="s"><v>{self.items.index(text)}</v></c>'

    def xml(self):
        body = ''.join(f'<si><t xml:space="preserve">{esc(t)}</t></si>' for t in self.items)
        return ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
                '<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
                f'count="{len(self.items)}" uniqueCount="{len(self.items)}">{body}</sst>')


def sheet(rows_xml, merge=''):
    return ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
            f'<sheetData>{rows_xml}</sheetData>{merge}</worksheet>')


def build(path):
    s = Strings()
    notes = (f'<row r="1">{s.cell("A1", "Made-up household spending, for Saldo tests.")}</row>'
             f'<row r="2">{s.cell("A2", "The data is on the sheet called 2026.")}</row>')

    rows = [f'<row r="1">{s.cell("A1", "Household spending 2026")}</row>',
            '<row r="3">' + s.cell('A3', 'Date') + s.cell('B3', 'What') + s.cell('C3', 'Category')
            + s.cell('D3', 'Amount') + s.cell('E3', 'Twice') + '</row>']
    r = 4
    for date, style, what, category, amount in ROWS:
        cells = [s.cell(f'A{r}', date) if isinstance(date, str) else f'<c r="A{r}" s="{style}"><v>{date}</v></c>',
                 s.cell(f'B{r}', what),
                 s.cell(f'C{r}', category)]
        if isinstance(amount, str):
            cells.append(s.cell(f'D{r}', amount))
        else:
            cells.append(f'<c r="D{r}"><v>{amount}</v></c>')
            cells.append(f'<c r="E{r}"><f>D{r}*2</f><v>{round(amount * 2, 2)}</v></c>')
        rows.append(f'<row r="{r}">' + ''.join(cells) + '</row>')
        r += 1
    total = round(sum(a for *_, a in ROWS if not isinstance(a, str)), 2)
    rows.append(f'<row r="{r}">' + s.cell(f'B{r}', 'Total') + f'<c r="D{r}"><f>SUM(D4:D{r - 1})</f><v>{total}</v></c></row>')

    data = sheet(''.join(rows), '<mergeCells count="1"><mergeCell ref="A1:D1"/></mergeCells>')
    with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr('[Content_Types].xml', CONTENT_TYPES)
        z.writestr('_rels/.rels', RELS)
        z.writestr('xl/workbook.xml', WORKBOOK)
        z.writestr('xl/_rels/workbook.xml.rels', WORKBOOK_RELS)
        z.writestr('xl/styles.xml', STYLES)
        z.writestr('xl/worksheets/sheet1.xml', sheet(notes))
        z.writestr('xl/worksheets/sheet2.xml', data)
        z.writestr('xl/sharedStrings.xml', s.xml())


def to_xls(xlsx):
    soffice = r'C:\Program Files\LibreOffice\program\soffice.exe'
    profile = tempfile.mkdtemp(prefix='saldo-lo-').replace(os.sep, '/')
    subprocess.run([soffice, f'-env:UserInstallation=file:///{profile}', '--headless', '--norestore',
                    '--convert-to', 'xls:MS Excel 97', '--outdir', HERE, xlsx], check=True, timeout=180)


if __name__ == '__main__':
    target = os.path.join(HERE, 'household.xlsx')
    build(target)
    print('wrote', target)
    if '--xls' in sys.argv:
        to_xls(target)
        print('wrote', os.path.join(HERE, 'household.xls'))
