# Integración de la carta con la API

Con MySQL configurado mediante `ConnectionStrings__Central` y `Pedidos__Habilitados=true`, la web puede utilizar las rutas bajo `/api/v1/public`.

En Development se permite por defecto el origen de Blazor `http://localhost:5080`. Para otros orígenes configurar en la API `Web__Origenes__0=https://carta.example`, `Web__Origenes__1=...` antes de iniciar. Usar origen exacto con esquema y puerto, sin ruta ni barra final. La lista sustituye al valor de desarrollo. En producción el acceso entre orígenes se deniega por defecto. No usar comodines. Las rutas POS quedan fuera de esta política.

1. Validar el QR con `POST /mesa/validar` y cargar `POST /carta/mesa`.
2. Abrir `POST /mesa/sesion` con el QR y usar el token de comensal devuelto como `Authorization: Bearer <token>`. No exponerlo en URLs ni logs.
3. Registrar con `POST /pedidos`. Reutilizar la misma `Idempotency-Key` y cuerpo al reintentar un envío incierto.
4. Para Mis pedidos, consultar `GET /pedidos?pagina=1&limite=50`. Devuelve un array de pedidos con el mismo formato que `GET /pedidos/{id}`, más recientes primero, con desempate por ID descendente. Página inicial 1, límite de 1 a 100. Una página vacía devuelve `[]`. Para varias páginas, deduplicar por ID si llegan pedidos nuevos durante la lectura.
5. Ante 400 revisar paginación. Ante 401 detener consultas y solicitar una sesión válida. El listado solo recupera pedidos de la identidad vigente. Una nueva sesión no recupera automáticamente la anterior. No reenviar pedidos inciertos sin verificar con caja.

Validar los preflight con `dotnet test tests/SisRestaurant.Api.Tests -c Release` y las consultas con `bash datos/verificar.sh` en el entorno aislado de CI. El cambio no activa el modo API de la web.

## Identificación de mesa y apertura de sesión

La validación devuelve también `salonId`, el mismo UUID que entrega el POS para esa mesa. El adaptador usa el valor al abrir una sesión. Si reutiliza una sesión anterior mantiene su clave original para no perder el carrito ni los reintentos pendientes. Con una API anterior el campo opcional toma Guid.Empty.

La API vuelve a comprobar el QR al abrir la sesión, incluso si el escaneo fue válido unos segundos antes. Ante errores evita incluir datos de la mesa.

| HTTP y código de /mesa/sesion | Acción |
| --- | --- |
| 400 qr_invalido | Revisar el formato del token. |
| 404 qr_invalido | Código desconocido o local, salón o mesa inactivos. Verificar con el personal. |
| 410 qr_revocado | El código de una mesa habilitada se reemplazó o revocó. Escanear el vigente. |
| 403 mesa_no_habilitada | El QR sigue vigente pero la mesa no tiene una atención abierta. Solicitar la apertura en caja. |

## Límites de la API pública

Cada instancia administra ventanas de un minuto por dirección IP observada y grupo. Los valores iniciales son configurables y requieren ajuste según la concurrencia del local.

| Variable | Solicitudes por minuto | Rutas |
| --- | ---: | --- |
| LimitesPublicos__Carta | 300 | Validación y consulta de carta |
| LimitesPublicos__Sesiones | 60 | Apertura de sesión |
| LimitesPublicos__Envios | 120 | Registro de pedido |
| LimitesPublicos__Consultas | 600 | Listado y detalle de pedidos |

Al exceder la cuota, HTTP 429 devuelve `demasiadas_solicitudes` y `reintentarEnSegundos`. La cabecera Retry-After se expone a los orígenes autorizados. Esperar el intervalo antes de reintentar. Para envíos inciertos conservar sesión, clave y cuerpo. Los controles de salud, el POS y las solicitudes OPTIONS de CORS quedan fuera de estas cuotas.

Los dispositivos detrás de una misma IP comparten el cupo. No se interpretan cabeceras de IP enviadas por el cliente. Si hay proxy inverso, configurar la IP real únicamente desde proxies de confianza o ajustar el límite en la entrada. No hay un contador compartido entre réplicas. Estos controles no prueban la presencia física en el local.

## Cierre de pestaña y prueba conjunta

La web conserva la credencial en sessionStorage. Si se pierde, un nuevo escaneo no acredita la identidad anterior. No recuperar pedidos por el QR común o por el número de mesa. Verificar con caja antes de volver a pedir. Una recuperación futura necesitará un mecanismo privado, revocable y limitado a la atención.

Para validar desde un celular físico, usar una instancia de pruebas con HTTPS, origen exacto autorizado, caja de prueba y mesa abierta. Comparar sede, salón y mesa con el POS. Reemplazar el QR después de validarlo y comprobar el 410 al intentar abrir la sesión anterior. Repetir con el QR vigente, registrar un pedido, decidir en caja y consultar el resultado en el celular. No publicar tokens ni capturas que los contengan.

## Volver a Mis pedidos después de cerrar la pestaña

1. Servir la carta y la API en el mismo origen HTTPS. Por ejemplo, si la carta se abre en `https://carta.example/`, configurar `Modo=Api` y `ApiBaseUrl=https://carta.example/`. Enrutar `/api/v1/public/` a la API y conservar HTTPS hasta Kestrel. No publicar las rutas del POS para la carta.
2. Mantener las claves de ASP.NET Core Data Protection protegidas y persistentes. Si hay varias réplicas deben compartir las claves y el identificador de aplicación. No registrar cookies, credenciales ni cuerpos de apertura.
3. Hacer un pedido, anotar el número, cerrar la pestaña y volver a escanear el mismo QR en el mismo perfil del navegador. Verificar en **Mis pedidos** que sigue el pedido original. En otro perfil debe aparecer una lista vacía. En equipos compartidos borrar los datos del sitio al cambiar de usuario.
4. Cerrar la atención desde caja y abrir otra. Confirmar desde una pestaña nueva que los pedidos previos ya no aparecen. Si se perdió la sesión durante un envío, consultar a caja antes de repetirlo.

Al reescanear, la carta añade el UUID opcional `comensalAnterior` a `POST /mesa/sesion`. El identificador guardado en el dispositivo permite seleccionar una cookie de recuperación protegida (`__Host-sis-`, HttpOnly, Secure, SameSite=Strict). La API requiere HTTPS y `Sec-Fetch-Site: same-origin`. Comprueba la credencial contra MySQL, el QR, la atención y el comensal. Recuperar conserva el vencimiento original de dos horas y no vuelve a enviar el pedido. Las consultas de pedidos siguen exigiendo Bearer.

Con HTTP, puertos distintos, datos del sitio borrados, cookies bloqueadas, credencial revocada o vencida, la carta solo puede abrir una sesión nueva si la mesa sigue habilitada. Las sesiones emitidas antes del despliegue carecen de cookie. La prueba `bash datos/verificar.sh` usa un certificado temporal y simula los encabezados del navegador. La prueba con celular físico se hace por separado.
