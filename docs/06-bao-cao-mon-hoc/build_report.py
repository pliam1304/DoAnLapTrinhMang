"""Build the editable Word report from its reviewed Markdown source."""
from pathlib import Path
from docx import Document
from docx.shared import Inches, Pt, RGBColor
from docx.oxml import OxmlElement
from docx.oxml.ns import qn

root = Path(__file__).resolve().parent
doc = Document()
sec = doc.sections[0]
sec.page_width, sec.page_height = Inches(8.5), Inches(11)
sec.top_margin = sec.bottom_margin = sec.left_margin = sec.right_margin = Inches(1)
for name in ['Normal', 'Title', 'Heading 1', 'Heading 2', 'List Bullet', 'Footer']:
    st = doc.styles[name]
    st.font.name = 'Times New Roman'
    st.font.color.rgb = RGBColor(0, 0, 0)
    st.font.size = Pt(12)
    fonts = st.element.get_or_add_rPr().get_or_add_rFonts()
    for attr in list(fonts.attrib):
        if 'Theme' in attr:
            del fonts.attrib[attr]
    fonts.set(qn('w:eastAsia'), 'Times New Roman')
    st.paragraph_format.line_spacing = 1.1
    st.paragraph_format.space_after = Pt(6)
doc.styles['Title'].font.size = Pt(18)
doc.styles['Heading 1'].font.size = Pt(15)
doc.styles['Heading 2'].font.size = Pt(13)
for name in ['Heading 1', 'Heading 2']:
    doc.styles[name].paragraph_format.space_before = Pt(12)
    doc.styles[name].paragraph_format.keep_with_next = True
for border in doc.styles['Title'].element.xpath('./w:pPr/w:pBdr/w:bottom'):
    border.set(qn('w:val'), 'nil')
for line in (root / '05-noi-dung-bao-cao-word.md').read_text().splitlines():
    if not line.strip():
        continue
    if line.startswith('# '):
        doc.add_paragraph(line[2:], 'Title')
    elif line.startswith('## '):
        doc.add_paragraph(line[3:], 'Heading 1')
    elif line.startswith('### '):
        doc.add_paragraph(line[4:], 'Heading 2')
    elif line.startswith('- '):
        doc.add_paragraph(line[2:], 'List Bullet')
    else:
        doc.add_paragraph(line)
p = sec.footer.paragraphs[0]
p.alignment = 1
field = OxmlElement('w:fldSimple')
field.set(qn('w:instr'), 'PAGE')
p._p.append(field)
doc.core_properties.title = 'Phần mềm Giám sát phòng máy và Remote Control mini'
doc.core_properties.subject = 'Bản thảo báo cáo môn Lập trình mạng'
doc.core_properties.author = 'Nhóm sinh viên [cần xác nhận]'
doc.save(root / 'bao-cao-do-an-lap-trinh-mang.docx')
