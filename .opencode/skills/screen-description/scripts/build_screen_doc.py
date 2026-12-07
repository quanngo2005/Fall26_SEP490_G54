"""Build a 'Function Details' screen description .docx from a JSON spec.

Usage: python build_screen_doc.py spec.json output.docx
"""
import json
import os
import sys

try:
    from docx import Document
    from docx.enum.text import WD_ALIGN_PARAGRAPH
    from docx.shared import Cm, Pt
except ModuleNotFoundError as exc:
    sys.stderr.write(
        f"Missing Python dependency ({exc.name}). Install with: pip install python-docx typing_extensions\n"
    )
    sys.exit(2)


def styled(doc, style, text="", bold=False, indent=None):
    p = doc.add_paragraph(style=style)
    p.alignment = WD_ALIGN_PARAGRAPH.JUSTIFY
    p.paragraph_format.space_after = Pt(0)
    if indent is not None:
        p.paragraph_format.left_indent = Cm(indent)
    if text:
        p.add_run(text).bold = bold
    return p


def heading(doc, text):
    styled(doc, "Normal", text, bold=True)


def bullets(doc, items, indent=1.0):
    for item in items:
        styled(doc, "List Bullet", item, indent=indent)


def titled_bullets(doc, items):
    for item in items:
        p = styled(doc, "List Bullet", indent=1.0)
        p.add_run(f"{item['title']}: ").bold = True
        p.add_run(item["detail"])


def add_screen(doc, s, first):
    if not first:
        doc.add_page_break()
    heading(doc, "Function Details")
    heading(doc, "Preconditions")
    bullets(doc, s.get("preconditions", []))

    heading(doc, "Process")
    for i, step in enumerate(s.get("process", []), 1):
        p = styled(doc, "Normal", indent=0.4)
        p.add_run(f"{i}.  {step['title']}:").bold = True
        bullets(doc, [step["detail"]], indent=1.4)

    heading(doc, "Postconditions")
    bullets(doc, s.get("postconditions", []))
    heading(doc, "Error Handling")
    titled_bullets(doc, s.get("errors", []))
    heading(doc, "Security Measures")
    bullets(doc, s.get("security", []))

    image = s.get("image")
    doc.add_paragraph()
    if image and os.path.exists(image):
        width = doc.sections[0].page_width - doc.sections[0].left_margin - doc.sections[0].right_margin
        pic = doc.add_paragraph()
        pic.alignment = WD_ALIGN_PARAGRAPH.CENTER
        pic.add_run().add_picture(image, width=width)
    else:
        styled(doc, "Normal", "[Screen picture not available]")
    cap = doc.add_paragraph()
    cap.alignment = WD_ALIGN_PARAGRAPH.CENTER
    cap.add_run(f"Figure: {s.get('screen', 'Screen')}").italic = True


def main():
    if len(sys.argv) < 3:
        sys.stderr.write("Usage: python build_screen_doc.py spec.json output.docx\n")
        sys.exit(2)
    spec_path, out_path = sys.argv[1], sys.argv[2]
    with open(spec_path, encoding="utf-8") as f:
        screens = json.load(f)
    if isinstance(screens, dict):
        screens = [screens]

    doc = Document()
    normal = doc.styles["Normal"]
    normal.font.name = "Calibri"
    normal.font.size = Pt(11)
    for i, s in enumerate(screens):
        add_screen(doc, s, i == 0)

    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    doc.save(out_path)
    print(f"Saved {out_path} ({len(screens)} screen(s))")


if __name__ == "__main__":
    main()
