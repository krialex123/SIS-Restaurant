"""Prueba local y acotada sobre sis_prueba. Solo desde verificar.sh."""
import json
import math
import os
import re
import ssl
import time
import uuid
from concurrent.futures import ThreadPoolExecutor
from threading import Barrier
from urllib.error import HTTPError
from urllib.request import Request, urlopen

if "Database=sis_prueba;" not in os.environ.get("ConnectionStrings__Central", "") or not __debug__:
    raise RuntimeError("Usar verificar.sh con Python sin optimización")

origen = "https://127.0.0.1:5198/"
base = "api/v1/public/"
tls = ssl.create_default_context(cafile=os.environ["SIS_CERT_PRUEBA"])
qr = {"token": "ab" * 32}
n = 20
barrera = Barrier(n, timeout=30)


def pedir(ruta, datos=None, estado=200, **cabeceras):
    headers = {"Content-Type": "application/json", "Sec-Fetch-Site": "same-origin", **cabeceras}
    req = Request(origen + ruta, json.dumps(datos).encode() if datos else None, headers)
    try:
        resp = urlopen(req, context=tls, timeout=20)
    except HTTPError as error:
        resp = error
    with resp:
        assert resp.status == estado, (ruta, resp.status, estado)
        return resp.read(), resp.headers


def api(*args, **kwargs):
    cuerpo, headers = pedir(base + args[0], *args[1:], **kwargs)
    return json.loads(cuerpo), headers


inicio, _ = pedir("")
assert pedir("mesa/" + qr["token"])[0] == inicio
script = re.search(rb'src="(_framework/blazor.webassembly[^"]*\.js)"', inicio)
assert script and pedir(script[1].decode())[0]
config = json.loads(pedir("appsettings.json")[0])
assert config["Modo"] == "Api" and config["ApiBaseUrl"] == origen
pedir("api/v1/pos/eventos", estado=404)


def cliente(i):
    api("mesa/validar", qr)
    carta, _ = api("carta/mesa", qr)
    sesion, headers = api("mesa/sesion", qr)
    cookie = headers["Set-Cookie"].split(";")[0]
    auth = {"Authorization": "Bearer " + sesion["token"]}
    clave = {"Idempotency-Key": str(uuid.uuid4())}
    pedido = dict(sesionMesaId=sesion["sesionMesaId"], sesionComensalId=sesion["sesionComensalId"],
                  versionCarta=carta["version"], medioPago="caja",
                  lineas=[dict(productoId=carta["productos"][0]["id"], cantidad=1)])
    barrera.wait()
    t = time.perf_counter()
    creado, _ = api("pedidos", pedido, 201, **auth, **clave)
    ms = (time.perf_counter() - t) * 1000
    assert api("pedidos", pedido, 200, **auth, **clave)[0] == creado
    nueva, _ = api("mesa/sesion", dict(qr, comensalAnterior=sesion["sesionComensalId"]), Cookie=cookie)
    assert nueva["sesionComensalId"] == sesion["sesionComensalId"]
    assert api("pedidos", Authorization="Bearer " + nueva["token"])[0] == [creado]
    return creado["id"], ms, auth


with ThreadPoolExecutor(n) as pool:
    resultados = list(pool.map(cliente, range(n)))
assert len({r[0] for r in resultados}) == n
tiempos = sorted(r[1] for r in resultados)
print(f"OK carga HTTPS: {n} pedidos, {n} reintentos, {n} recuperaciones. "
      f"POST creación p50={tiempos[9]:.0f}ms p95={tiempos[math.ceil(n*.95)-1]:.0f}ms")
# 40 aperturas previas, 20 adicionales. La cuota de sesiones no bloquea el seguimiento.
for _ in range(60 - 2*n):
    api("mesa/sesion", qr)
error, headers = api("mesa/sesion", qr, 429)
assert int(headers["Retry-After"]) == error["reintentarEnSegundos"] > 0
assert api("pedidos", **resultados[0][2])[0][0]["id"] == resultados[0][0]
print("OK cuota compartida: solicitud 61 limitada y seguimiento disponible")
