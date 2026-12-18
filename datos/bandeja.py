"""Pruebas de la bandeja HTTP contra sis_prueba, sin credenciales reales."""
import json
import sys
import uuid
from concurrent.futures import ThreadPoolExecutor
from urllib.error import HTTPError
from urllib.request import Request, urlopen

caja, otra, lector = "11"*32, "22"*32, "33"*32
listar = "pos/pedidos"
aceptar = {"aceptar": True}
rechazar = {"aceptar": False, "motivo": "Cocina cerrada"}


def api(ruta, token=caja, cuerpo=None, esperado=200, clave=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if clave:
        headers["Idempotency-Key"] = clave
    datos = None if cuerpo is None else json.dumps(cuerpo).encode()
    req = Request("http://127.0.0.1:5196/api/v1/" + ruta, datos, headers)
    try:
        respuesta = urlopen(req, timeout=15)
    except HTTPError as error:
        respuesta = error
    with respuesta:
        estados = esperado if isinstance(esperado, tuple) else (esperado,)
        assert respuesta.status in estados, (ruta, respuesta.status, estados)
        if respuesta.status >= 500:
            return None
        assert respuesta.headers["Cache-Control"] == "no-store"
        return json.loads(respuesta.read() or b"null")


def comprobar():
    primero, = api(listar)
    assert primero["estado"] == "Enviado" and primero["versionPedido"] == 1
    assert primero["total"] == 50 and primero["mesaNumero"] == 5
    assert primero["lineas"][0]["observacion"] == "Sin sal"
    assert "sesionComensalId" not in primero and "empresaId" not in primero
    ruta = listar + "/" + primero["id"]
    assert api(ruta) == primero
    assert api(listar, otra) == []
    api(ruta, otra, esperado=404)
    api(ruta+"/decision", otra, aceptar, 404)
    api(listar+"?limite=101", esperado=400)
    api(listar+"?pagina=0", esperado=400)
    for mal in ({}, {"aceptar": False}, {"aceptar": False, "motivo": "  "},
                {"aceptar": False, "motivo": "a"*201}, {"aceptar": True, "motivo": "otro"}):
        api(ruta+"/decision", cuerpo=mal, esperado=422)

    def decidir(cuerpo, dispositivo=caja):
        return api(ruta+"/decision", token=dispositivo, cuerpo=cuerpo, esperado=(200, 409))

    with ThreadPoolExecutor(2) as pool:
        uno, dos = pool.map(decidir, [aceptar, aceptar])
    assert uno == dos and uno["estado"] == "Aceptado" and uno["versionPedido"] == 2
    assert uno["estadoPago"] == "PendienteEnCaja" and api(ruta) == uno
    assert decidir(rechazar)["codigo"] == "ya_resuelto"

    qr = {"token": "ab"*32}
    sesion = api("public/mesa/sesion", None, qr)
    menu = api("public/carta/mesa", None, qr)
    linea = dict(productoId=menu["productos"][0]["id"], cantidad=1)
    pedido = dict(sesionMesaId=sesion["sesionMesaId"], sesionComensalId=sesion["sesionComensalId"],
                  versionCarta=menu["version"], medioPago="caja", comentario="Compartir",
                  lineas=[linea, dict(linea, observacion="Sin cebolla")])

    def crear():
        return api("public/pedidos", sesion["token"], pedido, 201, str(uuid.uuid4()))

    segundo = crear()
    ruta = listar + "/" + segundo["id"]
    pagina, = api(listar+"?pendientes=true&limite=1")
    assert pagina["id"] == segundo["id"] and pagina["lineas"] == segundo["lineas"]
    assert api(listar+"?numero="+segundo["numero"]) == [pagina]
    assert api(listar+"?mesaId="+str(uuid.uuid4())) == []
    assert len(api(listar+"?mesaId="+pagina["mesaId"])) == 2
    assert api(listar+"?limite=1&pagina=2") == [uno]
    assert decidir(rechazar) == decidir(rechazar)
    assert decidir(dict(rechazar, motivo="Otro"))["codigo"] == "ya_resuelto"
    vista = api("public/pedidos/"+segundo["id"], sesion["token"])
    assert vista["estado"] == "Rechazado" and vista["motivoRechazo"] == rechazar["motivo"]
    assert vista["estadoPago"] == "PendienteEnCaja"
    ruta = listar + "/" + crear()["id"]
    with ThreadPoolExecutor(2) as pool:
        respuestas = list(pool.map(decidir, [aceptar, rechazar], [caja, "44"*32]))
    assert sum(r.get("codigo") == "ya_resuelto" for r in respuestas) == 1
    assert api(ruta) in respuestas and api(listar+"?pendientes=true") == []


fase = sys.argv[1]
if fase == "sin_permiso":
    api(listar, None, esperado=401)
    api(listar, caja, esperado=403)
elif fase == "lectura":
    assert api(listar, lector) == []
    api(listar+"/"+str(uuid.uuid4())+"/decision", lector, aceptar, 403)
elif fase == "fallo":
    fila, = api(listar)
    api(listar+"/"+fila["id"]+"/decision", caja, aceptar, 500)
elif fase == "decisiones":
    comprobar()
else:
    raise ValueError(fase)
print("OK bandeja", fase)
