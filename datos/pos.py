"""Verificar exclusivamente en la instancia local descartable de verificar.sh."""
import json
import sys
from concurrent.futures import ThreadPoolExecutor
from urllib.error import HTTPError
from urllib.request import Request, urlopen

a, b, lectura = ("11"*32, "22"*32, "33"*32)


def api(ruta, token=None, metodo="GET", estado=200, cuerpo=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    req = Request("http://127.0.0.1:5196/api/v1/" + ruta,
                  json.dumps(cuerpo).encode() if cuerpo else None, headers, method=metodo)
    try:
        respuesta = urlopen(req, timeout=15)
    except HTTPError as error:
        respuesta = error
    with respuesta:
        assert respuesta.status == estado, (ruta, respuesta.status, estado)
        assert respuesta.headers["Cache-Control"] == "no-store"
        return json.loads(respuesta.read() or b"null")


def mesa(token):
    fila, = api("pos/mesas", token)
    assert fila["numero"] == 5 and "token" not in fila
    return fila


fase = sys.argv[1]
if fase == "inicial":
    for invalida in (None, "ab"*32, "00"*32, "corta"):
        api("pos/mesas", invalida, estado=401)
    centro, norte = mesa(a), mesa(b)
    assert centro["sucursalId"] != norte["sucursalId"]
    salon, = api("pos/salones", a)
    assert centro["salonId"] == salon["id"] and centro == mesa(lectura)
    qr_centro = {"token": "ab"*32}
    assert api("public/mesa/validar", None, "POST", 200, qr_centro)["salonId"] == salon["id"]
    for token, estado, codigo in [("mal", 400, "qr_invalido"), ("00"*32, 404, "qr_invalido"),
                                  ("ab"*32, 403, "mesa_no_habilitada")]:
        assert api("public/mesa/sesion", None, "POST", estado, {"token": token}) == {"codigo": codigo}
    ruta = "pos/mesas/" + norte["id"]
    local = "pos/mesas/" + centro["id"]
    api(ruta+"/abrir", a, "POST", 404)
    api(local+"/abrir", lectura, "POST", 403)
    api(local+"/qr", lectura, "POST", 403)
    with ThreadPoolExecutor(2) as pool:
        aperturas = list(pool.map(lambda _: api(local+"/abrir", a, "POST"), range(2)))
    assert aperturas[0] == aperturas[1] and aperturas[0] == {"sesionMesaId": mesa(a)["sesionMesaId"]}
elif fase == "rotacion":
    norte = mesa(b)
    ruta = "pos/mesas/" + norte["id"]
    sesion = api(ruta+"/abrir", b, "POST")["sesionMesaId"]
    anterior = api("public/mesa/sesion", None, "POST", 200, {"token": "cd"*32})
    qr = ruta+"/qr"
    api(qr, b, "POST", 409)
    rotar = qr+"/"+norte["qrId"]+"/reemplazar"
    nuevo = api(rotar, b, "POST")
    api(rotar, b, "POST", 409)
    api("public/mesa/validar", None, "POST", 410, {"token": "cd"*32})
    assert api("public/mesa/sesion", None, "POST", 410, {"token": "cd"*32}) == {"codigo": "qr_revocado"}
    consulta = "public/pedidos/11111111-1111-1111-1111-111111111111"
    api(consulta, anterior["token"], estado=401)
    cuerpo = {"token": nuevo["token"]}
    assert api("public/mesa/validar", None, "POST", 200, cuerpo)["mesaId"] == norte["id"]
    cliente = api("public/mesa/sesion", None, "POST", 200, cuerpo)
    api(ruta+"/cerrar/"+sesion, b, "POST", 204)
    api(consulta, cliente["token"], estado=401)
    assert api("public/mesa/sesion", None, "POST", 403, cuerpo)["codigo"] == "mesa_no_habilitada"
    siguiente = api(ruta+"/abrir", b, "POST")["sesionMesaId"]
    api(ruta+"/cerrar/"+sesion, b, "POST", 409)
    api(ruta+"/cerrar/"+siguiente, b, "POST", 204)
    api(qr+"/"+nuevo["qrId"], b, "DELETE", 204)
    api("public/mesa/validar", None, "POST", 410, cuerpo)
    assert api("public/mesa/sesion", None, "POST", 410, cuerpo)["codigo"] == "qr_revocado"
    assert mesa(b)["qrId"] is None
    emitido = api(qr, b, "POST")
    assert mesa(b)["qrId"] == emitido["qrId"]
elif fase == "pendiente":
    m = mesa(a)
    error = api("pos/mesas/"+m["id"]+"/cerrar/"+m["sesionMesaId"], a, "POST", 409)
    assert error["codigo"] == "pedidos_pendientes"
elif fase == "desconexion":
    fallo = api("pos/mesas", a, estado=503)
    assert set(fallo) == {"codigo", "correlacion"} and fallo["codigo"] == "central_no_disponible"
elif fase == "revocada":
    api("pos/salones", lectura, estado=401)
elif fase == "inactiva":
    m = mesa(b)
    assert not m["activo"]
    assert api("public/mesa/sesion", None, "POST", 404, {"token": "cd"*32})["codigo"] == "qr_invalido"
    api("pos/mesas/"+m["id"]+"/abrir", b, "POST", 409)
else:
    raise ValueError(fase)
print("OK POS", fase)
