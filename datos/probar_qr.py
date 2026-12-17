from pathlib import Path
from tempfile import TemporaryDirectory
from xml.etree import ElementTree
from qr_mesa import imprimir

with TemporaryDirectory() as carpeta:
    svg = Path(carpeta) / "mesa.svg"
    for base, token in [("http://carta.example", "ab"*32), ("https://carta.example", "corto")]:
        try:
            imprimir(base, token, svg)
        except ValueError:
            assert not svg.exists()
        else:
            raise AssertionError("Se aceptó una entrada inválida")
    imprimir("https://carta.example/", "ab"*32, svg)
    assert ElementTree.parse(svg).find(".//{http://www.w3.org/2000/svg}path") is not None
    try:
        imprimir("https://carta.example/", "cd"*32, svg)
    except FileExistsError:
        print("OK SVG sin sobrescribir el anterior")
    else:
        raise AssertionError("Se sobrescribió un QR existente")
