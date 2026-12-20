#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
: "${ConnectionStrings__Central:?Falta la conexión MySQL}"
: "${Kestrel__Certificates__Default__Path:?Falta el certificado TLS}"
: "${Kestrel__Certificates__Default__KeyPath:?Falta la clave TLS}"
export DOTNET_ENVIRONMENT=Production ASPNETCORE_ENVIRONMENT=Production
export Carta__Publicar=true Pos__Habilitado=false Pedidos__Habilitados=true
export Logging__LogLevel__Microsoft=Warning
exec dotnet SisRestaurant.Api.dll --urls "https://${SIS_ESCUCHA:-127.0.0.1:8443}"
