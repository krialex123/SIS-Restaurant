"""Pruebas HTTP de la API local iniciada por verificar.sh con sis_prueba."""
import json
import sys
from urllib.error import HTTPError
from urllib.request import Request, urlopen

validar = "mesa/validar"
carta = "carta/mesa"
cusco, urubamba = "ab" * 32, "cd" * 32


def consultar(ruta, token, esperado=200):
    solicitud = Request(
        "http://127.0.0.1:5196/api/v1/public/" + ruta,
        data=json.dumps({"token": token, "sucursalId": "ignorar"}).encode(),
        headers={"Content-Type": "application/json"},
    )
    try:
        respuesta = urlopen(solicitud, timeout=10)
    except HTTPError as error:
        respuesta = error
    with respuesta:
        assert respuesta.status == esperado, (ruta, respuesta.status, esperado)
        assert respuesta.headers["Cache-Control"] == "no-store"
        datos = json.load(respuesta)
        assert "empresaId" not in datos and "tokenHash" not in datos
        return datos


fase = sys.argv[1]
if fase == "inicial":
    for ruta in (validar, carta):
        consultar(ruta, "corto", 400)
        consultar(ruta, "00" * 32, 404)
    sedes = set()
    for token, nombre, precio, disponible in (
        (cusco, "Cusco", 25, True), (urubamba, "Urubamba", 22, False)
    ):
        mesa = consultar(validar, token)
        assert mesa["numero"] == 5 and mesa["sede"] == nombre and mesa["salon"] == "Principal"
        sedes.add(mesa["sucursalId"])
        menu = consultar(carta, token)
        assert menu["sucursalId"] == mesa["sucursalId"]
        plato, = menu["productos"]
        assert plato["precio"] == precio and plato["disponible"] is disponible
        assert plato["categoriaId"] == menu["categorias"][0]["id"]
    assert len(sedes) == 2
elif fase == "oculta":
    menu = consultar(carta, cusco)
    assert menu["productos"] == menu["categorias"] == [] and menu["moneda"] == "PEN"
    assert len(consultar(carta, urubamba)["productos"]) == 1
elif fase == "bloqueo":
    for ruta in (validar, carta):
        assert consultar(ruta, cusco, 410)["codigo"] == "qr_revocado"
        consultar(ruta, urubamba, 404)
else:
    raise ValueError(fase)
print("OK QR y carta por mesa", fase)
