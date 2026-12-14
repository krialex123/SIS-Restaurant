#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
python3 datos/sqlite/verificar.py
clave=$(openssl rand -hex 24)
id=$(docker run -d --rm --tmpfs /var/lib/mysql -p 127.0.0.1::3306 \
  -e MYSQL_RANDOM_ROOT_PASSWORD=yes -e MYSQL_DATABASE=sis_prueba \
  -e MYSQL_USER=prueba -e MYSQL_PASSWORD="$clave" mysql:8.4)
trap 'docker rm -f "$id" >/dev/null || true' EXIT
consulta() {
  docker exec -i -e MYSQL_PWD="$clave" "$id" mysql -h127.0.0.1 -uprueba sis_prueba
}
for intento in {1..60}; do
  if consulta <<< 'SELECT 1' >/dev/null 2>&1; then break; fi
  sleep 2
done
for archivo in 001_central ejemplo comprobar; do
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
export ConnectionStrings__Central="Server=127.0.0.1;Port=$puerto;Database=sis_prueba;User ID=prueba;Password=$clave"
dotnet run --project tests/Central/Central.csproj
