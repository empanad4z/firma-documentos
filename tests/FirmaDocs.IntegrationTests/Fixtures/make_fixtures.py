"""Builds the PDF fixtures for the tests: a valid two-page PDF and two encrypted copies."""
import sys
import pikepdf
from pikepdf import Name, Dictionary, Array

out = sys.argv[1]

def page(pdf, lines):
    font = pdf.make_indirect(Dictionary(Type=Name.Font, Subtype=Name.Type1, BaseFont=Name.Helvetica, Encoding=Name.WinAnsiEncoding))
    text = "BT /F1 14 Tf 72 760 Td 18 TL " + " ".join(f"({l}) Tj T*" for l in lines) + " ET"
    content = pdf.make_stream(text.encode("cp1252"))
    return pikepdf.Page(Dictionary(
        Type=Name.Page,
        MediaBox=Array([0, 0, 595, 842]),
        Resources=Dictionary(Font=Dictionary(F1=font)),
        Contents=content))

pdf = pikepdf.new()
pdf.pages.append(page(pdf, ["Contrato de prueba", "Documento de ejemplo para FirmaDocs."]))
pdf.pages.append(page(pdf, ["Segunda pagina", "Firmas al final del documento."]))
pdf.docinfo["/Title"] = "Contrato de prueba"
pdf.save(f"{out}/valid.pdf", deterministic_id=True)

src = pikepdf.open(f"{out}/valid.pdf")
src.save(f"{out}/encrypted-with-password.pdf",
         encryption=pikepdf.Encryption(user="secret", owner="owner", R=6))
src.save(f"{out}/encrypted-without-password.pdf",
         encryption=pikepdf.Encryption(user="", owner="owner", R=6, allow=pikepdf.Permissions(modify_other=False, modify_annotation=False, modify_assembly=False, modify_form=False)))
