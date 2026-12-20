# Fase 2 · Base central y operación local

El POS confirma en SQLite aun cuando haya internet. La API es la única puerta de acceso de los clientes al servidor MySQL. La carta web depende de conexión y puede mostrar la última disponibilidad publicada. Antes de validar un pedido se deben comprobar otra vez precios y existencias.

## Qué está implementado

- 001_central.sql crea 11 tablas InnoDB y la vista CartaPublicada. Es una migración SQL inicial para una base vacía. El contexto EF Core se registra al configurar ConnectionStrings__Central. El arranque no crea tablas ni sustituye las rutas de demostración.
- La empresa agrupa clientes y catálogo. Cada sucursal define moneda, versión de carta, publicación, precio, disponibilidad, dispositivos, salones, mesas y QR. Para dos RUC diferentes usar empresas independientes. No compartir automáticamente clientes entre empresas.
- Los UUID se escriben en formato D minúsculo. Las claves externas incluyen el ámbito del padre. La API debe resolver empresa y sucursal a partir de un contexto autorizado. Un UUID por sí solo no acredita acceso.
- Un cliente sin documento lleva tipo y número NULL. Normalizar al importar. Nunca generar un cliente obligatorio por cada comensal. Los QR guardan el hash de 32 bytes. Al reemplazar uno, revocar el anterior y crear el nuevo en una sola transacción.
- La sincronización opcional de pedidos requiere instalación explícita en el archivo SQLite existente. La cola experimental de ventas sigue aislada. Los productos centrales todavía no son una réplica del catálogo local.

## Desarrollo en Windows

Con Docker Desktop en modo Linux, desde la raíz, definir SIS_MYSQL_PASSWORD con una clave de desarrollo propia y conservarla fuera de Git. El volumen conserva los datos y la clave original entre reinicios.

```powershell
docker compose -f datos/compose.yaml up -d --wait
docker compose -f datos/compose.yaml exec mysql mysql -u sis_dev -p sis_restaurant -e "SHOW FULL TABLES"
$env:ConnectionStrings__Central = "Server=127.0.0.1;Port=3316;Database=sis_restaurant;User ID=sis_dev;Password=$env:SIS_MYSQL_PASSWORD"
dotnet run --project src/api/SisRestaurant.Api.csproj
```

El puerto se publica solo en loopback. Usar una clave hexadecimal para este ejemplo. No publicar credenciales ni registros del contenedor. La cuenta de desarrollo no es una cuenta de producción. Para detener el servidor conservando los datos usar docker compose -f datos/compose.yaml stop. La inicialización solo ocurre en el primer arranque de un volumen vacío. Para posteriores cambios preparar migraciones numeradas y probar restauración desde una copia.

## Prueba descartable

Desde la raíz con Bash, Docker, Python 3, OpenSSL y .NET 10 ejecutar `bash datos/verificar.sh`. Se crea sis_prueba en un contenedor efímero aparte. Los datos ficticios no entran en sis_restaurant. Se comprueban precios de S/ 25 y S/ 22, dos mesas 5, clientes sin documento, rotación de QR, reversión y seis rechazos. Finalmente EF consulta la vista filtrando ambas claves. Para probar únicamente SQLite ejecutar `python datos/sqlite/verificar.py`.

## Siguiente integración

1. Mapear los identificadores existentes en una copia respaldada. No aplicar 001_cola.sql a la base real mientras no esté integrado con el historial de migraciones de EF Core del POS.
2. Escribir venta, detalles, pago, stock, caja y Outbox en la misma transacción local. Al fallar la escritura debe revertirse todo. Una caja principal por sede en este piloto.
3. Un servicio local envía tras confirmar y revisa pendientes cada 5 segundos con conexión. Reintenta con el mismo OperacionId y espera progresiva al desconectarse.
4. En MySQL confirmar Inbox y efecto de negocio en una sola transacción. Si se repite la operación, comparar huella y devolver el resultado previo o informar conflicto. Confirmar Outbox solo tras acuse durable. La restricción única por sí sola no resuelve la sincronización.
5. Integrar caja, cocina y ventas con los pedidos de mesa. Todavía no hay reservas ni pedidos remotos offline. Si dos cajas independientes quedan desconectadas, el stock requiere conciliación. No habilitar múltiples escritores sin resolver esa política.

## Consulta de mesa y carta con MySQL

Con Central configurada, enviar por HTTPS un POST con JSON `{"token":"<64 caracteres hexadecimales en minúscula>"}`. La API calcula SHA-256 sobre los 32 bytes decodificados. Mantener el token fuera de registros y parámetros de URL de la API.

- `/api/v1/public/mesa/validar` devuelve token, sucursalId, sede, mesaId, salon, numero y venceUtc. Las dos horas orientan a la interfaz como en el simulador. No se crea una sesión de servidor ni se concede permiso para pedir.
- `/api/v1/public/carta/mesa` vuelve a validar el QR y entrega la carta de la sede resuelta en MySQL. Un producto agotado sigue visible con disponible en falso. Uno sin publicar se omite. La disponibilidad corresponde al catálogo y no reserva stock.
- Ambas rutas responden 400 por formato incorrecto, 404 por QR desconocido o local, empresa, salón o mesa inactivos y 410 por revocación en una mesa habilitada. Sin Central las rutas no se registran.
- La web aún usa sus adaptadores anteriores. Al conectarla, enviar el token en ambas consultas y descartar la caché al cambiar de mesa. El GET de demostración permanece independiente.

`bash datos/verificar.sh` levanta también la API en el puerto local 5196 y usa curl y Python para probar dos mesas 5, carta vacía, agotados, QR revocado y salón inactivo. No reutilizar los tokens de prueba fuera de ese contenedor.

## Pedidos QR con MySQL

Antes de actualizar la API, aplicar `datos/mysql/002_pedidos.sql` una sola vez sobre 001. El cambio a CartaEfectiva es obligatorio incluso con los pedidos apagados. Compose instala 001, 002, 003, 004 y 005 en volúmenes nuevos. Para un volumen existente, detener la API, respaldar la base y probar primero la restauración en otra instancia. Usar una cuenta de migraciones autorizada para crear tablas, vista y trigger. En caso de error restaurar la copia porque el DDL confirma por separado. Conservar los permisos de administración fuera de la API.

Activar en pruebas con `ConnectionStrings__Central` y `Pedidos__Habilitados=true`. La API de apertura y cierre se describe más abajo. Falta conectar la interfaz WPF. Un QR por sí solo permite leer la carta. Para pedir se exige una sesión de mesa abierta. No hay comprobación de presencia física. Mantener la función desactivada en producción hasta disponer de controles operativos y límites de solicitudes.

### Contrato para el adaptador web

1. Enviar `POST /api/v1/public/mesa/sesion` con el mismo JSON de validación del QR. Responde 403 si no está habilitada. Conservar sesionMesaId, sesionComensalId, venceUtc y el nuevo token privado durante los reintentos. Caduca a las dos horas y pierde acceso por cierre de mesa o revocación del QR. Usar HTTPS y excluir tokens y cabeceras de los registros.
2. Leer la versión y productos de `POST /api/v1/public/carta/mesa` con el QR original. Enviar `POST /api/v1/public/pedidos` con `Authorization: Bearer <token privado>` e `Idempotency-Key: <UUID>`. Ejemplo con identificadores ficticios

```json
{
  "sesionMesaId": "690e776d-dd9f-4f1a-8311-e10848b70cc0",
  "sesionComensalId": "edbbe83f-035a-4468-bf29-e2d0fb925ed1",
  "versionCarta": 1,
  "medioPago": "caja",
  "comentario": "Para compartir",
  "lineas": [{"productoId":"44fbde80-8a40-5d89-8366-5d80da724bce","cantidad":2,"observacion":"Sin sal"}]
}
```

3. La creación devuelve 201 con el pedido, estado Enviado y pago PendienteEnCaja. Guardar la clave antes de enviar. Ante red incierta reintentar con la misma sesión, clave y cuerpo. 200 devuelve el pedido existente. 409 conflicto_idempotencia indica que cambió el contenido. Ante 409 carta_cambiada refrescar la carta y solicitar confirmación antes de generar otra clave. 422 indica campos inválidos. El límite inicial es 100 líneas distintas por producto y observación, 1 a 20 unidades por línea y 140 caracteres por comentario u observación.
4. Consultar `GET /api/v1/public/pedidos/{id}` con el mismo Bearer. 401 indica sesión inválida. 404 evita revelar pedidos ajenos. Al perder la sesión con un envío incierto, verificar con caja antes de repetir el pedido.

El servidor toma los precios vigentes y conserva los importes históricos. El trigger incrementa VersionCarta al actualizar precio, publicación o disponibilidad de ProductoSucursal. Los bloqueos activos se comprueban al enviar. Los demás escritores del catálogo deben versionar también cambios de moneda, altas, bajas y sustituciones dentro de su transacción. No se descuenta inventario ni se registra un cobro. El POS puede consumir EventoSincronizacion siguiendo la sección de sincronización.

Ejecutar `bash datos/verificar.sh` para reproducir las pruebas HTTP y SQL en sis_prueba. El ajuste de permisos para crear triggers en ese contenedor descartable no se aplica al servidor del restaurante.

## Control de mesas desde el POS

Aplicar `datos/mysql/003_acceso_pos.sql` sobre 002 con una cuenta de migración, primero en una copia. Para la prueba local es suficiente ejecutar `bash datos/verificar.sh`. La prueba usa un contenedor descartable y credenciales ficticias. No ejecutar los INSERT de esa prueba en el restaurante. Si la actualización falla, desactivar Pos y restaurar la copia previa en lugar de borrar tablas.

Configurar `ConnectionStrings__Central` y `Pos__Habilitado=true` en la API. Los pedidos tienen un interruptor independiente, `Pedidos__Habilitados=true`. En desarrollo, las rutas de demostración de salones y mesas solo se usan con el POS central apagado. No se necesita cambiar la URL de los listados para probar el adaptador de escritorio.

### Dar acceso a una caja de prueba

1. Registrar el dispositivo en Dispositivo bajo su empresa y sucursal. Generar 32 bytes aleatorios por caja mediante un generador criptográfico. En PowerShell 7 se puede usar el siguiente bloque. El valor privado queda en memoria y la salida muestra únicamente la huella.

```powershell
$bytes = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
$tokenPos = [Convert]::ToHexString($bytes).ToLowerInvariant()
$huella = [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($bytes))
$huella
```

2. Sustituir los cuatro marcadores y ejecutar la sentencia con una cuenta de administración. El ejemplo da acceso durante ocho horas y permite operar mesas. Conceder GestionQr solo al dispositivo encargado de los códigos. Con ambos permisos a cero solo se consultan salones y mesas. La bandeja tiene permisos independientes.

```sql
INSERT INTO AccesoPos (EmpresaId,SucursalId,DispositivoId,Huella,GestionMesas,GestionQr,VenceUtc)
VALUES ('<empresa>','<sucursal>','<dispositivo>',UNHEX('<huella>'),1,0,UTC_TIMESTAMP(6)+INTERVAL 8 HOUR);
```

3. Enviar el token privado mediante `Authorization: Bearer <tokenPos>` únicamente desde el POS por HTTPS. No colocarlo en Blazor, archivos versionados, capturas ni URL. La autenticación identifica al dispositivo. El inicio de sesión individual del cajero sigue pendiente. Para revocar, actualizar RevocadoUtc con UTC_TIMESTAMP(6) filtrando empresa, sucursal y dispositivo. Para renovar, reemplazar Huella y VenceUtc y limpiar RevocadoUtc en esa misma fila.

### Contrato para escritorio

Rutas relativas a `/api/v1/pos`. No se envían empresa, sucursal ni credenciales de MySQL. Los cambios usan las claves devueltas por la consulta más reciente y no necesitan cuerpo.

| Método y ruta | Resultado |
| --- | --- |
| GET /salones | Lista de salones con id, nombre, activo y sucursalId. |
| GET /mesas | Incluye salonId, numero, capacidad, activo, sesionMesaId y qrId. Los dos últimos son nulos si la mesa está cerrada o sin QR vigente, respectivamente. Filtrar por salonId. |
| POST /mesas/{mesaId}/abrir | Devuelve sesionMesaId. Una apertura simultánea devuelve la misma sesión. |
| POST /mesas/{mesaId}/cerrar/{sesionId} | 204 al cerrar. Bloquea el cierre si quedan pedidos en atención o sin pagar, salvo rechazados o cancelados. Una solicitud antigua no cierra una sesión nueva. |
| POST /mesas/{mesaId}/qr | Emite el primer QR o uno nuevo tras revocar. Devuelve qrId y token una sola vez. |
| POST /mesas/{mesaId}/qr/{qrId}/reemplazar | Revoca el anterior y emite el nuevo en la misma transacción. Las sesiones de cliente asociadas al QR anterior pierden acceso. |
| DELETE /mesas/{mesaId}/qr/{qrId} | Revoca el código vigente y devuelve 204. |

Los listados conservan restauranteId como alias de sucursalId para el adaptador de demostración. Una mesa activa está habilitada, una abierta tiene sesionMesaId. Una mesa cerrada permite consultar la carta con un QR vigente. Se requiere sesión abierta para pedir. La rotación no elimina pedidos existentes. Evitar rotar durante la atención salvo extravío o exposición.

Ante 401 revisar la credencial, ante 403 revisar los permisos del dispositivo. 404 indica mesa no visible. Ante 409 recargar el estado antes de decidir. No repetir automáticamente la emisión si se perdió la respuesta. Consultar qrId y reemplazar explícitamente si se perdió el token. Ante 503 mantener las ventas locales y reintentar la consulta. HistorialMesaPos registra las operaciones confirmadas por dispositivo sin guardar el token.

### Imprimir el QR

La herramienta genera un SVG de la dirección /mesa/{token} en el equipo del encargado. Usar una carpeta privada fuera del repositorio. El SVG contiene el acceso a la mesa. Introducir el token del QR cuando se solicite, nunca la credencial del POS.

```powershell
python -m pip install qrcode==8.2
python datos/probar_qr.py
python datos/qr_mesa.py https://carta.example "$HOME/mesa-5.svg"
```

Sustituir el dominio de ejemplo por la raíz de la carta. Verificar en un teléfono la sede, el salón y la mesa antes de colocar el impreso. El servidor web debe evitar registrar la ruta completa del QR.

## Bandeja de pedidos QR en caja

Antes de actualizar una API con el POS activo, respaldar la base y aplicar `datos/mysql/004_bandeja_pos.sql` una vez sobre 003. El acceso del POS consulta los dos campos nuevos incluso si los pedidos están apagados. Validar primero en una copia. Si falla la migración, volver a la versión anterior y restaurar el respaldo. El inicio de la API no migra volúmenes existentes.

La bandeja requiere Central, `Pos__Habilitado=true`, `Pedidos__Habilitados=true` y el Bearer del dispositivo. Al migrar, todas las cajas comienzan sin acceso a pedidos. Un administrador puede habilitar una sola caja sustituyendo los tres UUID y comprobando que se actualiza una fila.

```sql
UPDATE AccesoPos SET VerPedidos=1, DecidirPedidos=1
WHERE EmpresaId='<empresa>' AND SucursalId='<sucursal>' AND DispositivoId='<dispositivo>';
```

Para lectura sin decisión usar VerPedidos=1 y DecidirPedidos=0. Para revocar ambos ponerlos a cero. Nunca enviar el token del dispositivo a la web del comensal.

### Contrato para el escritorio

| Operación | Comportamiento |
| --- | --- |
| GET /api/v1/pos/pedidos | Devuelve un arreglo de pedidos QR de la sucursal, más recientes primero. Incluye los resueltos. |
| GET /api/v1/pos/pedidos?pendientes=true | Solo solicitudes pendientes de decisión. Un pedido aceptado sin pagar deja esta lista y permanece en la general. |
| GET /api/v1/pos/pedidos/{id} | Consulta el detalle actual por UUID, incluso si la mesa se cerró. |
| POST /api/v1/pos/pedidos/{id}/decision | Recibe JSON y devuelve el pedido actualizado. |

El listado admite filtros combinables `mesaId` (UUID de la mesa), `numero` (número exacto del pedido), `pagina` (desde 1) y `limite` (1 a 100, por defecto 50). Cada elemento incluye id, numero, sucursalId, sesionMesaId, mesaId, mesaNumero, salonId, salon, registradoUtc, moneda, total, medioPago, estado, estadoPago, versionPedido, comentario, motivoRechazo y lineas con nombre, productoId, cantidad, precioUnitario, subtotal y observacion. Los importes son los del pedido original.

En WPF actualizar por id y conservar la versión más reciente. No usar el número de mesa como clave. Al cambiar la lista durante la paginación, refrescar desde la primera página. La bandeja no sustituye al consumo durable de eventos en SQLite.

Aceptar con `{"aceptar":true}` o rechazar con `{"aceptar":false,"motivo":"Cocina cerrada"}`. El motivo se muestra al comensal. Usar entre 1 y 200 caracteres tras recortar espacios. No incluir datos internos. La API pasa de Enviado a Aceptado o Rechazado, registra el dispositivo y genera un evento en la misma transacción. El comensal puede consultar el resultado con su sesión vigente mediante GET /api/v1/public/pedidos/{id}.

Si se pierde la respuesta, repetir el mismo cuerpo para el mismo pedido. El servidor responde 200 con el estado actual sin duplicar el historial. Un cambio de decisión o de motivo devuelve 409 y exige refrescar. 400 indica filtros inválidos, 401 credencial inválida, 403 permiso insuficiente, 404 pedido inexistente o ajeno y 422 decisión inválida.

Aceptar mantiene el pago pendiente. Rechazar tampoco crea un cobro. Excluir los rechazados de las cuentas por cobrar aunque el campo de pago siga pendiente. Esta entrega no registra ventas, no modifica inventario y no envía comandas a cocina.

### Reproducción

Ejecutar `bash datos/verificar.sh` desde la raíz. Los casos de bandeja crean datos temporales en sis_prueba. El escenario de reversión provoca un fallo al insertar el evento y comprueba que el pedido siga pendiente sin un nuevo registro de historial. También se prueban solicitudes simultáneas con decisiones iguales y opuestas.

## Sincronización de pedidos QR

El piloto guarda en el mismo archivo SQLite del POS las últimas versiones de pedidos QR y las decisiones de caja. No importa ventas, comprobantes, pagos, turnos ni existencias. El cliente utiliza la API y jamás necesita la contraseña de MySQL. La opción está apagada por defecto.

### Preparar una caja de prueba

1. Detener el POS y preparar una copia consistente y respaldada. Verificar las migraciones EF del POS en esa copia. Usar un archivo por dispositivo y no abrir dos instancias sobre el mismo archivo.
2. Aplicar `datos/mysql/005_recepcion_pos.sql` después de 004 si el volumen ya existe. En la API habilitar Central, `Pos__Habilitado=true` y `Pedidos__Habilitados=true`. Conceder VerPedidos al dispositivo y DecidirPedidos solo si está autorizado.
3. En la copia SQLite existente ejecutar una vez `datos/sqlite/002_pedidos_pos.sql`. No aplicar el prototipo `001_cola.sql`. El siguiente ejemplo de PowerShell utiliza sqlite3 y comprueba primero que la ruta corresponde a un archivo existente.

```powershell
if (-not (Test-Path -LiteralPath $env:RUTA_DB -PathType Leaf)) { throw "Selecciona la copia de pruebas" }
sqlite3 -bail "$env:RUTA_DB" ".read datos/sqlite/002_pedidos_pos.sql"
if ($LASTEXITCODE -ne 0) { throw "Revisar la copia antes de continuar" }
```

4. Definir en el proceso del escritorio `SIS_API_URL` con la raíz HTTPS sin el sufijo /api/v1, `SIS_EMPRESA_ID`, `SIS_SUCURSAL_ID` y `SIS_DISPOSITIVO_ID` con los UUID provisionados, `SIS_TOKEN_POS` con el secreto del dispositivo y `SIS_SYNC_PEDIDOS=1`. No escribir secretos en el repositorio, argumentos ni capturas. HTTP se admite solo en loopback para pruebas. Reiniciar el POS.
5. Comprobar la primera sincronización en línea. El archivo queda ligado a esa empresa, sucursal y dispositivo. No cambiar sus identificadores para reutilizarlo en otro local. Para detener los reintentos desactivar SIS_SYNC_PEDIDOS y reiniciar. No eliminar el archivo ni las decisiones pendientes.

### Contrato para la interfaz

En WPF `App.BandejaQr` expone la bandeja opcional y `App.EstadoPedidos` el último estado del proceso. Conectar los controles al usuario autorizado. Leer SQLite fuera del hilo visual con `Leer()`. Cada fila contiene el JSON de detalle de caja, la versión y ResultadoDecision. Encolar una sola vez con `Encolar(id, true)` o `Encolar(id, false, motivo)`. La autorización local refleja el último permiso conocido. La API vuelve a validar permisos en cada envío.

- pendiente significa que la decisión solo está en el equipo. No tratarla como cobro ni enviar una segunda comanda.
- confirmada significa que la API aceptó el cambio o reconoció un reintento idéntico.
- conflicto conserva el estado central. Mostrarlo al cajero y no sobreescribirlo automáticamente.

La interfaz visual debe distinguir estos casos. No almacenar el token en la bandeja. Ante pérdida de permisos el encargado debe verificar la autorización antes de reanudar envíos.

### Recuperación

GET /api/v1/pos/eventos entrega hasta 25 avisos sin confirmar por dispositivo. El cliente obtiene el detalle actual, ignora versiones anteriores y confirma cada aviso con POST /api/v1/pos/eventos/{id}/confirmar después del commit SQLite. Un acuse repetido es seguro. Los acuses se registran en RecepcionEventoPos, sin marcar el evento global para todas las cajas. Una caída de red no borra la cola. El intervalo normal es 5 segundos después de cada ciclo con espera progresiva hasta 60 segundos tras errores. Al reiniciar se vuelve a consultar la API. Sin internet se conservan los pedidos descargados. Los nuevos se reciben al recuperar la conexión.

Restaurar una copia antigua es distinto de reiniciar. Detener la caja, conservar y conciliar las decisiones aún pendientes del archivo anterior y respaldar ambas bases. Para descargar otra vez el historial retenido, un administrador debe retirar los acuses en RecepcionEventoPos **solo** de la empresa, sucursal y dispositivo restaurados. Los eventos centrales deben conservarse. Las decisiones que únicamente existían en un archivo perdido no se recuperan desde MySQL.

Ejecutar `bash datos/verificar.sh` para la integración entre la API, MySQL descartable y un archivo SQLite temporal. Incluye fallo antes del commit, acuse repetido, dos cajas, pérdida de conexión, reapertura, aceptación ya registrada con respuesta incierta, conflicto y rechazo. No prueba la interfaz gráfica.
