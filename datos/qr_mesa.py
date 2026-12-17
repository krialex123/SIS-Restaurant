"""Crear el SVG localmente desde el token devuelto al emitir o reemplazar un QR."""
import argparse
import getpass
import os
import re
from urllib.parse import urlsplit

import qrcode
from qrcode.image.svg import SvgPathImage


def imprimir(base, token, salida):
    url = urlsplit(base)
    if (url.scheme != "https" or not url.hostname or url.username is not None
            or url.query or url.fragment or "\\" in base or any(c.isspace() for c in base)):
        raise ValueError("Indica la raíz HTTPS de la carta sin parámetros ni credenciales.")
    if not re.fullmatch("[0-9a-f]{64}", token):
        raise ValueError("Token de mesa inválido.")
    qr = qrcode.QRCode(border=4)
    qr.add_data(base.rstrip("/") + "/mesa/" + token)
    imagen = qr.make_image(image_factory=SvgPathImage)
    with open(salida, "xb", opener=lambda ruta, flags: os.open(ruta, flags, 0o600)) as archivo:
        imagen.save(archivo)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", help="URL HTTPS de la carta web")
    parser.add_argument("salida", help="Nuevo archivo SVG fuera del repositorio")
    args = parser.parse_args()
    imprimir(args.base, getpass.getpass("Token de mesa (entrada oculta): "), args.salida)
    print("SVG creado. Comprobar la sede y la mesa antes de imprimir sobre fondo blanco.")
