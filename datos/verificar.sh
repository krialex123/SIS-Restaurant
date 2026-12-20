#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
python3 datos/sqlite/verificar.py
clave=$(openssl rand -hex 24)
id=$(docker run -d --rm --tmpfs /var/lib/mysql -p 127.0.0.1::3306 \
  -e MYSQL_RANDOM_ROOT_PASSWORD=yes -e MYSQL_DATABASE=sis_prueba \
  -e MYSQL_USER=prueba -e MYSQL_PASSWORD="$clave" mysql:8.4 --log-bin-trust-function-creators=1)
trap 'docker rm -f "$id" >/dev/null || true' EXIT
consulta() {
  docker exec -i -e MYSQL_PWD="$clave" "$id" mysql -h127.0.0.1 -uprueba sis_prueba
}
for intento in {1..60}; do
  if consulta <<< 'SELECT 1' >/dev/null 2>&1; then break; fi
  sleep 2
done
for archivo in 001_central 002_pedidos 003_acceso_pos 004_bandeja_pos 005_recepcion_pos ejemplo comprobar; do
  consulta < "datos/mysql/$archivo.sql"
done
while IFS='|' read -r codigo sentencia; do
  [[ $codigo =~ ^[0-9]+$ ]] || continue
  if mensaje=$(consulta <<< "$sentencia" 2>&1); then
    echo "Faltó el rechazo $codigo"; exit 1
  fi
  grep -q "ERROR $codigo " <<< "$mensaje" || { echo "$mensaje"; exit 1; }
  echo "Rechazo esperado $codigo"
done < datos/mysql/rechazos.txt
puerto=$(docker port "$id" 3306/tcp | cut -d: -f2)
export ConnectionStrings__Central="Server=127.0.0.1;Port=$puerto;Database=sis_prueba;Connection Timeout=3;User ID=prueba;Password=$clave"
dotnet run --project tests/Central/Central.csproj

# Los tokens conocidos existen únicamente en el contenedor efímero sis_prueba.
consulta <<'SQL'
INSERT INTO MesaQr(EmpresaId,SucursalId,Id,MesaId,TokenHash)
 SELECT EmpresaId,SucursalId,UUID(),Id,
 UNHEX(SHA2(UNHEX(REPEAT(IF(SucursalId='8a6e3396-bc1b-5318-b839-8271de4df195','ab','cd'),32)),256))
 FROM Mesa;
SQL
dotnet build src/api/SisRestaurant.Api.csproj
tls=$(mktemp -d)
trap 'rm -rf "$tls"; docker rm -f "$id" >/dev/null || true' EXIT
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj '/CN=localhost' \
  -addext 'subjectAltName=IP:127.0.0.1' -keyout "$tls/key.pem" -out "$tls/cert.pem" 2>/dev/null
export SIS_CERT_PRUEBA="$tls/cert.pem"
Kestrel__Certificates__Default__Path="$tls/cert.pem" Kestrel__Certificates__Default__KeyPath="$tls/key.pem" \
Pos__Habilitado=true Pedidos__Habilitados=true dotnet run --no-launch-profile --no-build --project src/api/SisRestaurant.Api.csproj -- --urls "http://127.0.0.1:5196;https://127.0.0.1:5197" &
api=$!
trap 'rm -rf "$tls"; kill "$api" 2>/dev/null || true; docker rm -f "$id" >/dev/null || true' EXIT
curl --retry 20 --retry-connrefused --retry-delay 1 -fsS http://127.0.0.1:5196/health/live
python3 datos/mesa.py inicial
consulta <<'SQL'
INSERT INTO Dispositivo(EmpresaId,SucursalId,Id,Nombre)
 SELECT EmpresaId,Id,UUID(),'Caja B' FROM Sucursal WHERE Nombre='Urubamba';
INSERT INTO Dispositivo(EmpresaId,SucursalId,Id,Nombre)
 SELECT EmpresaId,Id,UUID(),'Lectura' FROM Sucursal WHERE Nombre='Cusco';
INSERT INTO AccesoPos(EmpresaId,SucursalId,DispositivoId,Huella,GestionMesas,GestionQr,VenceUtc)
 SELECT EmpresaId,SucursalId,Id,
 UNHEX(SHA2(UNHEX(REPEAT(CASE Nombre WHEN 'Caja A' THEN '11' WHEN 'Caja B' THEN '22' ELSE '33' END,32)),256)),
 Nombre<>'Lectura',Nombre<>'Lectura',UTC_TIMESTAMP(6)+INTERVAL 1 HOUR FROM Dispositivo;
SQL
python3 datos/pos.py inicial
python3 datos/bandeja.py sin_permiso
consulta <<< "UPDATE AccesoPos SET VerPedidos=1,DecidirPedidos=GestionMesas"
python3 datos/bandeja.py lectura
consulta <<< "UPDATE AccesoPos SET RevocadoUtc=UTC_TIMESTAMP(6) WHERE GestionMesas=0"
python3 datos/pos.py revocada
consulta <<'SQL'
INSERT INTO Dispositivo(EmpresaId,SucursalId,Id,Nombre)
 SELECT EmpresaId,Id,UUID(),'Caja A2' FROM Sucursal WHERE Nombre='Cusco';
INSERT INTO AccesoPos(EmpresaId,SucursalId,DispositivoId,Huella,VerPedidos,DecidirPedidos,VenceUtc)
 SELECT EmpresaId,SucursalId,Id,UNHEX(SHA2(UNHEX(REPEAT('44',32)),256)),1,1,
 UTC_TIMESTAMP(6)+INTERVAL 1 HOUR FROM Dispositivo WHERE Nombre='Caja A2';
SQL
# Fallo intencional al guardar el último registro de la transacción.
consulta <<< "ALTER TABLE EventoSincronizacion ADD CONSTRAINT fallo_prueba CHECK (VersionPedido>1)"
python3 datos/pedidos.py fallo
consulta <<'SQL'
CREATE TEMPORARY TABLE SinResiduos (Ok INT NOT NULL CHECK (Ok=1));
INSERT INTO SinResiduos SELECT COUNT(*)=0 FROM Pedido;
INSERT INTO SinResiduos SELECT COUNT(*)=0 FROM PedidoDetalle;
INSERT INTO SinResiduos SELECT COUNT(*)=0 FROM PedidoEstadoHistorial;
INSERT INTO SinResiduos SELECT COUNT(*)=0 FROM SolicitudIdempotente;
ALTER TABLE EventoSincronizacion DROP CHECK fallo_prueba;
SQL
python3 datos/pedidos.py inicial
python3 datos/pos.py pendiente
consulta <<'SQL'
CREATE TEMPORARY TABLE ControlPedido (Ok INT NOT NULL CHECK (Ok=1));
INSERT INTO ControlPedido SELECT COUNT(*)=1 AND MAX(Total)=50 FROM Pedido;
INSERT INTO ControlPedido SELECT COUNT(*)=1 AND MAX(PrecioUnitario)=25 FROM PedidoDetalle;
INSERT INTO ControlPedido SELECT COUNT(*)=1 FROM PedidoEstadoHistorial;
INSERT INTO ControlPedido SELECT COUNT(*)=1 FROM SolicitudIdempotente;
INSERT INTO ControlPedido SELECT COUNT(*)=1 FROM EventoSincronizacion;
ALTER TABLE EventoSincronizacion ADD CONSTRAINT fallo_decision CHECK (VersionPedido=1);
SQL
python3 datos/bandeja.py fallo
consulta <<'SQL'
CREATE TEMPORARY TABLE DecisionRevertida (Ok INT NOT NULL CHECK (Ok=1));
INSERT INTO DecisionRevertida SELECT COUNT(*)=1 FROM Pedido WHERE Estado='pendienteAceptacion' AND VersionPedido=1;
INSERT INTO DecisionRevertida SELECT COUNT(*)=1 FROM PedidoEstadoHistorial;
ALTER TABLE EventoSincronizacion DROP CHECK fallo_decision;
SQL
python3 datos/bandeja.py decisiones
python3 datos/pos.py pendiente
consulta <<'SQL'
CREATE TEMPORARY TABLE DecisionUnica (Ok INT NOT NULL CHECK (Ok=1));
INSERT INTO DecisionUnica SELECT COUNT(*)=3 FROM Pedido WHERE VersionPedido=2 AND EstadoPago='PendienteEnCaja';
INSERT INTO DecisionUnica SELECT COUNT(*)=3 FROM PedidoEstadoHistorial h JOIN Dispositivo d
 ON d.EmpresaId=h.EmpresaId AND d.SucursalId=h.SucursalId AND h.ActorId=d.Id
 WHERE h.VersionPedido=2 AND d.Nombre IN ('Caja A','Caja A2');
INSERT INTO DecisionUnica SELECT COUNT(*)=3 FROM EventoSincronizacion WHERE VersionPedido=2;
SQL
SIS_PRUEBA_SYNC=sis_prueba dotnet run --project tests/Sincronizacion/Sincronizacion.csproj
consulta <<'SQL'
CREATE TEMPORARY TABLE ControlSync (Ok INT NOT NULL CHECK(Ok=1));
INSERT INTO ControlSync SELECT COUNT(*)=12 FROM RecepcionEventoPos;
INSERT INTO ControlSync SELECT COUNT(*)=12 FROM EventoSincronizacion;
INSERT INTO ControlSync SELECT COUNT(*)=6 FROM Pedido WHERE EstadoPago='PendienteEnCaja';
SQL
# Probar una segunda instancia con el paquete de publicación real y cuotas independientes.
bash despliegue/publicar.sh "$tls/publicada" https://127.0.0.1:5198
(
  Kestrel__Certificates__Default__Path="$tls/cert.pem" Kestrel__Certificates__Default__KeyPath="$tls/key.pem" \
  SIS_ESCUCHA=127.0.0.1:5198 bash "$tls/publicada/iniciar.sh" &
  carta=$!
  trap 'kill "$carta" 2>/dev/null || true' EXIT
  curl --cacert "$tls/cert.pem" --retry 20 --retry-connrefused --retry-delay 1 -fsS https://127.0.0.1:5198/health/live
  python3 datos/carga.py
)
consulta <<'SQL'
CREATE TEMPORARY TABLE ControlCarga (Ok INT NOT NULL CHECK(Ok=1));
INSERT INTO ControlCarga SELECT COUNT(*)=26 FROM Pedido;
INSERT INTO ControlCarga SELECT COUNT(*)=32 FROM EventoSincronizacion;
SQL
consulta <<< "UPDATE ProductoSucursal SET Precio=26 WHERE Precio=25"
python3 datos/pedidos.py precio
consulta <<< "INSERT INTO ProductoBloqueo(EmpresaId,SucursalId,Id,ProductoId,MotivoInterno,ActorId) SELECT EmpresaId,SucursalId,UUID(),ProductoId,'prueba',UUID() FROM ProductoSucursal WHERE Precio=26"
python3 datos/pedidos.py bloqueo
consulta <<< "UPDATE ProductoSucursal SET Precio=25 WHERE Precio=26"
consulta <<< "UPDATE ProductoSucursal SET Publicado=0 WHERE Precio=25"
python3 datos/mesa.py oculta
python3 datos/pos.py rotacion
consulta <<< "UPDATE MesaQr SET RevocadoUtc=UTC_TIMESTAMP(6) WHERE SucursalId='8a6e3396-bc1b-5318-b839-8271de4df195'; UPDATE Salon SET Activo=0 WHERE SucursalId='2fbd1143-92e5-57d4-9ff3-0b71eda4c336';"
python3 datos/mesa.py bloqueo
python3 datos/pos.py inactiva
consulta <<'SQL'
CREATE TEMPORARY TABLE ControlPos (Ok INT NOT NULL CHECK (Ok=1));
INSERT INTO ControlPos SELECT COUNT(*)=1 FROM SesionMesa WHERE CierreUtc IS NULL;
INSERT INTO ControlPos SELECT COUNT(*)=1 FROM HistorialMesaPos WHERE Accion='reemplazar';
INSERT INTO ControlPos SELECT COUNT(*)=3 FROM HistorialMesaPos WHERE Accion='abrir';
SQL


# Al final apagar solo la instancia temporal. Comprobar una nueva consulta sin MySQL.
docker stop -t 5 "$id" >/dev/null
python3 datos/pos.py desconexion
