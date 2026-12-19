# Integración de la carta con la API

Con MySQL configurado mediante `ConnectionStrings__Central` y `Pedidos__Habilitados=true`, la web puede utilizar las rutas bajo `/api/v1/public`.

En Development se permite por defecto el origen de Blazor `http://localhost:5080`. Para otros orígenes configurar en la API `Web__Origenes__0=https://carta.example`, `Web__Origenes__1=...` antes de iniciar. Usar origen exacto con esquema y puerto, sin ruta ni barra final. La lista sustituye al valor de desarrollo. En producción el acceso entre orígenes se deniega por defecto. No usar comodines. Las rutas POS quedan fuera de esta política.

1. Validar el QR con `POST /mesa/validar` y cargar `POST /carta/mesa`.
2. Abrir `POST /mesa/sesion` con el QR y usar el token de comensal devuelto como `Authorization: Bearer <token>`. No exponerlo en URLs ni logs.
3. Registrar con `POST /pedidos`. Reutilizar la misma `Idempotency-Key` y cuerpo al reintentar un envío incierto.
4. Para Mis pedidos, consultar `GET /pedidos?pagina=1&limite=50`. Devuelve un array de pedidos con el mismo formato que `GET /pedidos/{id}`, más recientes primero, con desempate por ID descendente. Página inicial 1, límite de 1 a 100. Una página vacía devuelve `[]`. Para varias páginas, deduplicar por ID si llegan pedidos nuevos durante la lectura.
5. Ante 400 revisar paginación. Ante 401 detener consultas y solicitar una sesión válida. El listado solo recupera pedidos de la identidad vigente. Una nueva sesión no recupera automáticamente la anterior. No reenviar pedidos inciertos sin verificar con caja.

Validar los preflight con `dotnet test tests/SisRestaurant.Api.Tests -c Release` y las consultas con `bash datos/verificar.sh` en el entorno aislado de CI. El cambio no activa el modo API de la web.
