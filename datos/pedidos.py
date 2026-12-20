"""Ejecutar solo desde verificar.sh contra el contenedor de prueba."""
import json
import os
import ssl
import sys
import uuid
from concurrent.futures import ThreadPoolExecutor
from urllib.error import HTTPError
from urllib.request import Request, urlopen


def api(ruta, cuerpo=None, token=None, clave=None, esperado=(200,)):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if clave:
        headers["Idempotency-Key"] = clave
    req = Request("http://127.0.0.1:5196/api/v1/public/" + ruta,
                  json.dumps(cuerpo).encode() if cuerpo is not None else None, headers)
    try:
        respuesta = urlopen(req, timeout=20)
    except HTTPError as error:
        respuesta = error
    with respuesta:
        assert respuesta.status in esperado, (ruta, respuesta.status, esperado)
        return respuesta.status, json.loads(respuesta.read() or b"null")


qr = {"token": "ab" * 32}
otra = {"token": "cd" * 32}
fase = sys.argv[1]
api("mesa/sesion", otra, esperado=(403,))
def abrir(anterior=None, cookie=None, sitio="same-origin"):
    headers = {"Content-Type": "application/json", "Sec-Fetch-Site": sitio}
    if cookie:
        headers["Cookie"] = cookie
    cuerpo = dict(qr, comensalAnterior=anterior)
    req = Request("https://127.0.0.1:5197/api/v1/public/mesa/sesion",
                  json.dumps(cuerpo).encode(), headers)
    contexto = ssl.create_default_context(cafile=os.environ["SIS_CERT_PRUEBA"])
    with urlopen(req, timeout=20, context=contexto) as resp:
        return json.load(resp), resp.headers.get("Set-Cookie")


if fase == "inicial":
    sesion, cabecera = abrir()
    assert cabecera.startswith("__Host-sis-")
    assert all(v in cabecera.lower() for v in ("secure", "httponly", "samesite=strict", "expires=", "path=/"))
    assert sesion["token"] not in cabecera
else:
    _, sesion = api("mesa/sesion", qr)
token = sesion["token"]
_, carta = api("carta/mesa", qr)
plato, = carta["productos"]
linea = dict(productoId=plato["id"], cantidad=2, observacion="Sin sal", precio=1)
pedido = dict(sesionMesaId=sesion["sesionMesaId"], sesionComensalId=sesion["sesionComensalId"],
              versionCarta=carta["version"], medioPago="caja", lineas=[linea], total=1)
clave = str(uuid.uuid4())
if fase == "fallo":
    api("pedidos", pedido, token, clave, (500,))
elif fase == "inicial":
    api("pedidos", esperado=(401,))
    api("pedidos", token=qr["token"], esperado=(401,))
    assert api("pedidos", token=token)[1] == []
    api("pedidos", pedido, qr["token"], clave, (401,))
    api("pedidos", pedido, token, None, (422,))
    for cambio in [dict(medioPago="online"), dict(lineas=[]), dict(lineas=[linea, linea]),
                   dict(comentario="x"*141), dict(lineas=[dict(linea, cantidad=21)])]:
        api("pedidos", pedido | cambio, token, clave, (422,))
    api("pedidos", dict(pedido, sesionMesaId=str(uuid.uuid4())), token, clave, (401,))

    def enviar(_):
        return api("pedidos", pedido, token, clave, (200, 201))

    with ThreadPoolExecutor(2) as pool:
        respuestas = list(pool.map(enviar, range(2)))
    assert sorted(r[0] for r in respuestas) == [200, 201]
    resultado = respuestas[0][1]
    assert resultado == respuestas[1][1]
    assert resultado["total"] == 50 and resultado["lineas"][0]["precioUnitario"] == 25
    assert resultado["estado"] == "Enviado" and resultado["estadoPago"] == "PendienteEnCaja"
    ruta = "pedidos/" + resultado["id"]
    assert api(ruta, token=token)[1] == resultado
    anterior = sesion["sesionComensalId"]
    cookie = cabecera.split(";")[0]
    recuperada, renovacion = abrir(anterior, cookie)
    assert renovacion is None and recuperada["token"] == token
    assert recuperada["sesionComensalId"] == anterior
    assert api(ruta, token=recuperada["token"])[1] == resultado
    for ajena, _ in (abrir(anterior), abrir(anterior, cookie + "xxx"),
                     abrir(str(uuid.uuid4()), cookie), abrir(anterior, cookie, "cross-site")):
        assert ajena["sesionComensalId"] != anterior
        api(ruta, token=ajena["token"], esperado=(404,))
    print("OK recuperación HTTPS del pedido y aislamiento de comensales")
    otro = api("mesa/sesion", qr)[1]["token"]
    api(ruta, token=otro, esperado=(404,))
    assert api("pedidos", token=token)[1] == [resultado]
    assert api("pedidos?pagina=1&limite=1", token=token)[1] == [resultado]
    assert api("pedidos?pagina=2&limite=1", token=token)[1] == []
    assert api("pedidos?sesionComensalId=" + sesion["sesionComensalId"], token=otro)[1] == []
    for filtro in ("pagina=0", "limite=0", "limite=101", "pagina=2147483647"):
        api("pedidos?" + filtro, token=token, esperado=(400,))
    api("pedidos", dict(pedido, comentario="otro"), token, clave, (409,))
elif fase == "precio":
    assert plato["precio"] == 26 and carta["version"] == 2
    api("pedidos", dict(pedido, versionCarta=1), token, clave, (409,))
elif fase == "bloqueo":
    assert not plato["disponible"]
    api("pedidos", pedido, token, clave, (409,))
else:
    raise ValueError(fase)
print("OK pedidos", fase)
