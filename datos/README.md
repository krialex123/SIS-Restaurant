# Fase 2 · Base central y operación local

El POS confirma en SQLite aun cuando haya internet. La API es la única puerta de acceso de los clientes al servidor MySQL. La carta web depende de conexión y puede mostrar la última disponibilidad publicada. Antes de validar un pedido se deben comprobar otra vez precios y existencias.

## Qué está implementado

- 001_central.sql crea 11 tablas InnoDB y la vista CartaPublicada. Es una migración SQL inicial para una base vacía. El contexto EF Core se registra al configurar ConnectionStrings__Central. El arranque no crea tablas ni sustituye las rutas de demostración.
- La empresa agrupa clientes y catálogo. Cada sucursal define moneda, versión de carta, publicación, precio, disponibilidad, dispositivos, salones, mesas y QR. Para dos RUC diferentes usar empresas independientes. No compartir automáticamente clientes entre empresas.
- Los UUID se escriben en formato D minúsculo. Las claves externas incluyen el ámbito del padre. La API debe resolver empresa y sucursal a partir de un contexto autorizado. Un UUID por sí solo no acredita acceso.
- Un cliente sin documento lleva tipo y número NULL. Normalizar al importar. Nunca generar un cliente obligatorio por cada comensal. Los QR guardan el hash de 32 bytes. Al reemplazar uno, revocar el anterior y crear el nuevo en una sola transacción.
- La cola SQLite se prueba en un archivo temporal. No se ha migrado el POS ni se ha habilitado envío automático. Los productos centrales todavía no son una réplica del catálogo local.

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

Antes de actualizar la API, aplicar `datos/mysql/002_pedidos.sql` una sola vez sobre 001. El cambio a CartaEfectiva es obligatorio incluso con los pedidos apagados. Compose instala ambas migraciones en volúmenes nuevos. Para un volumen existente, detener la API, respaldar la base y probar primero la restauración en otra instancia. Usar una cuenta de migraciones autorizada para crear tablas, vista y trigger. En caso de error restaurar la copia porque el DDL confirma por separado. Conservar los permisos de administración fuera de la API.

Activar en pruebas con `ConnectionStrings__Central` y `Pedidos__Habilitados=true`. La interfaz del personal para abrir y cerrar SesionMesa está pendiente. Un QR por sí solo permite leer la carta. Para pedir se exige una sesión de mesa abierta. No hay comprobación de presencia física. Mantener la función desactivada en producción hasta disponer de controles operativos y límites de solicitudes.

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

El servidor toma los precios vigentes y conserva los importes históricos. El trigger incrementa VersionCarta al actualizar precio, publicación o disponibilidad de ProductoSucursal. Los bloqueos activos se comprueban al enviar. Los demás escritores del catálogo deben versionar también cambios de moneda, altas, bajas y sustituciones dentro de su transacción. No se descuenta inventario ni se registra un cobro. EventoSincronizacion queda pendiente de consumo por el POS.

Ejecutar `bash datos/verificar.sh` para reproducir las pruebas HTTP y SQL en sis_prueba. El ajuste de permisos para crear triggers en ese contenedor descartable no se aplica al servidor del restaurante.
