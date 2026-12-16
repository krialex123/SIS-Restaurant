# Compatibilidad de EF Core con MySQL central

Experimento independiente de la solución. Requiere Docker con contenedores Linux.
Desde la raíz en PowerShell:

```powershell
$env:CLAVE_PRUEBA = [guid]::NewGuid().ToString("N")
try {
    docker compose -f experimentos/mysql/compose.yaml run --rm verifica
    if ($LASTEXITCODE -ne 0) { throw "Falló la prueba de compatibilidad" }
} finally {
    docker compose -f experimentos/mysql/compose.yaml down
    Remove-Item Env:CLAVE_PRUEBA
}
```

Se esperan tres líneas OK y salida 0. MySQL 8.4 usa memoria temporal y no publica puertos.
La prueba crea tablas ficticias únicamente en sis_prueba. No usa el archivo del POS.

Decisión provisional: conservar SQLite para las ventas locales y la cola Outbox.
La API recibiría cada operación con su identificador original. En MySQL, Inbox y
venta deben confirmarse juntas. Si la respuesta se pierde, un reintento idéntico
debe recuperar el resultado previo sin repetir el cobro. El prototipo solo detecta
el duplicado. Antes de producción falta comparar el contenido del reintento,
devolver el resultado original y probar concurrencia y desconexión real.
No se implementan aún sincronización, pagos ni migraciones.
