#!/usr/bin/env bash
# Generar una carpeta nueva fuera del repositorio. No copiar secretos a wwwroot.
set -euo pipefail
destino=$(realpath -m "${1:?Indicar carpeta nueva}")
origen=${2:?Indicar origen HTTPS}
cd "$(dirname "$0")/.."
[[ "$destino" != "$PWD" && "$destino" != "$PWD/"* && ! -e "$destino" ]] || {
  echo "Usar una carpeta nueva fuera del repositorio" >&2; exit 1;
}
[[ "$origen" =~ ^https://[a-zA-Z0-9.-]+(:[0-9]{1,5})?/?$ ]] || { echo "Origen HTTPS inválido" >&2; exit 1; }
web=$(mktemp -d)
trap 'rm -rf "$web"' EXIT
dotnet publish src/web/SisRestaurant.Web.csproj -c Release -o "$web"
dotnet publish src/api/SisRestaurant.Api.csproj -c Release -o "$destino"
cp -R "$web/wwwroot" "$destino/"
python3 - "$destino/wwwroot/appsettings.json" "$origen" <<'PY'
import json, pathlib, sys
archivo = pathlib.Path(sys.argv[1])
config = json.loads(archivo.read_text(encoding="utf-8-sig"))
config.update(Modo="Api", ApiBaseUrl=sys.argv[2].rstrip("/") + "/")
archivo.write_text(json.dumps(config), encoding="utf-8")
for sufijo in (".br", ".gz"):
    pathlib.Path(str(archivo) + sufijo).unlink(missing_ok=True)
PY
cp despliegue/iniciar.sh "$destino/"
