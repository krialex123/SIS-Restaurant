# AVANCE — Aplicación web (Integrante 3)

## Fase 2 · Entrega 3 — Observación posterior a la 3.ª revisión del PR #39 (cambio rápido entre pedidos)

- **Problema:** en `PedidoDetalle.razor`, si la consulta de A seguía en curso al abrir B, `_consultando` podía impedir que arrancara la consulta de B; la respuesta tardía de A podía mostrarse en la pantalla de B y, si A estaba finalizado, detener el seguimiento de B.
- **Solución:** el ciclo de consulta y seguimiento se encapsuló en `src/web/Services/SeguimientoPedidoDetalle.cs`, que usa `PedidoDetalle.razor`. Cada cambio de pedido crea una generación nueva, cancela el `CancellationTokenSource` de la anterior y consulta el pedido nuevo de inmediato. Solo la generación vigente puede cambiar el detalle, los avisos, el estado de consulta y el seguimiento; las respuestas tardías de pedidos anteriores se descartan. Al salir de la pantalla (`DisposeAsync`) se cancela la consulta pendiente y el seguimiento. Un nuevo dibujado con el mismo `Id` no reinicia la consulta.
- **Pruebas:** `RevisionPr39CuartaTests.cs` (8 casos, deterministas, sin timers reales).
- **Chromium:** se repitió el recorrido en Chromium headless (Playwright) con la publicación Release en `Modo = Api` contra una API stub HTTP local: cambio rápido A → B, privacidad de avisos en dispositivo compartido y recuperación ante respuesta inválida. Bitácora en `docs/evidencias/entrega-3/prueba-integracion-chromium.txt` y capturas `rev4-*.png`.

---

## Fase 2 · Entrega 3 — Tercera revisión técnica del PR #39 (`feature/fase-02-web-entrega-3`)

Resuelve los 3 puntos de la tercera revisión sobre `7749b09`, manteniendo 0 cambios fuera de `src/web/**` y `tests/SisRestaurant.Web.Tests/**`.

- **Punto 1 (avisos de atenciones anteriores en dispositivos compartidos):** cuando hay envíos sin respuesta que no pertenecen al comensal actual (otra mesa, otra atención u otro comensal), `MisPedidos.razor` y `Revision.razor` ya no muestran sede, salón, mesa, hora, atención ni referencia: solo un aviso genérico (`EnvioPedidoState.MensajeAvisoGenericoEnviosPrevios`), porque compartir una pestaña o dispositivo no acredita identidad. «Ocultar este aviso» (`OcultarAvisoGenericoEnviosPrevios`) solo oculta el aviso para el comensal actual en esa sesión; `DescartarPendienteDeOtraAtencionAsync` ya nunca borra un pendiente. Se mantiene el bloqueo de reintentos manuales y automáticos entre atenciones. El propio comensal, si vuelve a su misma sesión, sigue viendo «Estamos verificando tu pedido» y puede verificarlo con la misma clave.
- **Punto 2 (consulta individual con respuesta inválida):** `PedidoServiceApi.ConsultarAsync` (`GET /api/v1/public/pedidos/{id}`) trata HTTP 200 con cuerpo vacío, JSON malformado, `null`, ID ausente, vacío o distinto del solicitado como `ConsultaPedidoInvalidaException`, con `Warning` que solo indica el tipo de incidencia (sin cuerpo, tokens ni credenciales). `EnvioPedidoState.ConsultarAsync` lo devuelve como `EstadoConsulta.RespuestaInvalida`; `PedidoDetalle.razor` muestra «No pudimos actualizar tu pedido. Vuelve a consultar en un momento.», conserva el último estado válido marcado como **pendiente de actualización** y permite volver a consultar (solo GET). `401`/`403`/`410` (sesión inválida) y `404` (no encontrado) siguen diferenciados.
- **Punto 3 (mensaje de verificación en caja):** se quitaron las referencias de 8 caracteres y la promesa de buscar por ellas en caja. Para un envío incierto propio se usa: «No pudimos confirmar si tu pedido llegó. Antes de volver a pedir, consulta con caja para evitar duplicados.»
- **Pruebas:** `RevisionPr39TerceraTests.cs` (17 casos).

---

## Fase 2 · Entrega 3 — Segunda revisión técnica del PR #39 (`feature/fase-02-web-entrega-3`)

Resuelve los 5 puntos de la segunda revisión sobre `a45ed4c`, manteniendo 0 cambios fuera de `src/web/**` y `tests/SisRestaurant.Web.Tests/**`.

- **Punto 1 (bloqueo de reintento en otra atención + separación de consulta sin POST):** `EnvioPedidoState.ReintentarAsync` bloquea tanto reintentos manuales como automáticos si cambia mesa, atención o comensal; `PedidoServiceApi.EnviarAsync` valida también coincidencia de contexto antes de enviar cualquier `POST`; `MisPedidos.razor` elimina el botón que llamaba a `ReintentarAsync` y ofrece verificación informativa con caja + descarte sin ejecutar `POST`; `PendientesDeOtrasAtenciones` nunca expone ni permite borrar referencias de otro comensal en dispositivo compartido.
- **Punto 2 (200/201 no interpretable):** `PedidoServiceApi.LeerPedidoConfirmadoAsync` convierte cuerpo vacío, JSON malformado o pedido sin ID válido en `RespuestaPedidoInciertaException`, tratada por `EnvioPedidoState` como envío incierto (`Verificando`) conservando carrito, cuerpo y misma `Idempotency-Key` hasta recuperar con una sola alta.
- **Punto 3 (totales incompletos en «Mis pedidos»):** `PedidoServiceApi.LeerPaginaPedidosAsync` distingue `[]` válido de cuerpo vacío, `null`, objeto no-arreglo, JSON malformado o registros `null`/sin ID válido en cualquier página, lanzando `ListadoPedidosIncompletoException` para ocultar totales parciales y ofrecer reintento.
- **Punto 4 (ciclo de vida de `_listadosEnCurso`):** `ListarPropiosAsync` usa `TaskCompletionSource` registrado bajo lock antes de iniciar el trabajo, corre con `CancellationToken.None` (cada solicitante espera con `.WaitAsync(ct)` para que cancelar el 1.º no aborte al 2.º) y garantiza limpieza antes de completar tras éxito, error o cancelación.
- **Pruebas:** `RevisionPr39SegundaTests.cs` (+15 casos nuevos). Build Release con 0 advertencias y **398 / 398 pruebas en verde** (265 web, 24 API, 109 POS).

---

## Fase 2 · Entrega 3 — Primera revisión técnica del PR #39 (`feature/fase-02-web-entrega-3`)

Atiende todas las observaciones de la primera revisión técnica sobre `75a913f`, manteniendo 0 cambios fuera de `src/web/**` y `tests/SisRestaurant.Web.Tests/**`.

### 1. Invalidación y recuperación de sesiones
- `MesaServiceApi` implementa `InvalidarSesion(ContextoMesa)`, elimina la entrada de caché y guarda huellas SHA-256 de tokens e identidades rechazadas para **nunca reutilizar un token previamente rechazado por el servidor** aunque `VenceUtc` siga vigente localmente.
- `MesaState.InvalidarSesionActualAsync` limpia inmediatamente memoria, `sessionStorage` (`sisweb.mesa`, `sisweb.identidades`) e identidad local (`localStorage`), conservando únicamente el motivo diferenciado (`UltimaInvalidacion`) para informar al cliente.
- `ErrorSesionApi` diferencia los 4 motivos según código HTTP y JSON `{ codigo }`: **sesión vencida** (`sesion_vencida`/401), **atención cerrada** (`atencion_cerrada`/`sesion_cerrada`), **QR revocado** (`qr_revocado`/410) y **mesa temporalmente bloqueada / no habilitada** (`mesa_no_habilitada`/`mesa_bloqueada`/403).
- `PedidoDetalle`, `MisPedidos` y `Revision` detienen inmediatamente el polling, muestran el mensaje diferenciado y ofrecen reescanear. Al abrir una nueva atención (`PaginaMesa`), `LimpiarHistorialDeOtrasAtencionesAsync` limpia el historial previo y `EnvioPedidoState` protege los envíos inciertos sin reenvío automático.

### 2. Paginación y consistencia de importes
- `PedidoServiceApi.ListarPropiosAsync` recupera todas las páginas (`pagina=1, 2, ...`, tope de seguridad 100 páginas), deduplica por `id` entre páginas y hace *coalescing* de llamadas concurrentes por sesión para evitar consultas simultáneas innecesarias.
- Ante interrupción de conexión en una página intermedia lanza `ListadoPedidosIncompletoException`; `EnvioPedidoState.ListarAsync()` devuelve `EstadoConsulta.Incompleto` y `MisPedidos.razor` oculta totales parciales mostrando aviso y botón «Reintentar carga completa».

### 3. Tratamiento de estados desconocidos
- Agregados `EstadoPedido.Desconocido` y `EstadoPago.Desconocido` (nunca se asume `Enviado` ni `PendienteEnCaja` ante valores no reconocidos, vacíos o respuestas incompletas sin número/total).
- Excluidos explícitamente de `PendienteDePago` y `ConfirmadoPagado` (totales en `MisPedidos.razor`), con aviso visible de verificación con caja en `MisPedidos` y `PedidoDetalle`.
- Registro de incidencias en `ILogger<PedidoServiceApi>` (`Warning`) con `SanitizarParaLog` (trunca y redacta cualquier cadena tipo Bearer/token, sin credenciales ni datos sensibles).

### 4. Compilación y pruebas
- **Build Release:** 0 advertencias, 0 errores.
- **Pruebas automatizadas:** **383 / 383 en verde** (`SisRestaurant.Web.Tests`: **250/250**, +11 pruebas nuevas en `RevisionPr39Tests.cs`; `SisRestaurant.Api.Tests`: **24/24**; `PosCafeteria.Tests`: **109/109**).

---

## Fase 2 · Entrega 3 — De la carta al pedido real (`feature/fase-02-web-entrega-3`)

Integra `src/web` con los endpoints públicos reales de `src/api` en `main` (PR #36, #37 y #38, commit base `74b7b6c`), manteniendo 0 cambios fuera de `src/web/**` y `tests/SisRestaurant.Web.Tests/**`.

### 1. Adaptadores HTTP reales (`Modo = Api`)
- **`MesaServiceApi`:** encadena `POST /api/v1/public/mesa/validar` y `POST /api/v1/public/mesa/sesion`. Conserva `sesionMesaId`, `sesionComensalId`, `TokenComensal` (Bearer) y `venceUtc` solo en `sessionStorage` (nunca en `localStorage`). Reutiliza la sesión vigente del mismo comensal para rondas sucesivas y nunca crea otra al refrescar la carta. Maneja `400/404 qr_invalido`, `410 qr_revocado` y `403 mesa_no_habilitada`.
- **`CatalogoServiceApi`:** migrado a `POST /api/v1/public/carta/mesa` enviando `{"token":"<QR>"}` (sustituye `GET /carta` de demo). Lee `version` como `long`, moneda, categorías, productos y disponibilidad por sede; ante `410`/`400`/`404` detiene consultas y pide reescanear.
- **`PedidoServiceApi`:** implementa `POST /api/v1/public/pedidos`, `GET /api/v1/public/pedidos/{id}` y `GET /api/v1/public/pedidos?pagina=1&limite=50` usando únicamente `Authorization: Bearer <TokenComensal>` (nunca el QR). Valida y combina líneas idénticas, envía `Idempotency-Key` en GUID formato `D`, maneja `201`, `200`, `409 carta_cambiada`, `409 conflicto_idempotencia`, `400/422`, `401/403/410` y propaga `503`/red como `HttpRequestException` para reintento seguro con idéntica clave.
- **`AdaptadoresWeb`:** `Modo = Api` registra los 3 adaptadores reales (`EstadoIntegracion.TodoReal = true`); `Modo = Simulado` mantiene la simulación local claramente identificada como DEMO.

### 2. Comportamiento, estados y UX
- **Estados terminales y pago:** se agregaron `EstadoPedido.Cancelado` y `EstadoPedido.Finalizado` (alineados con `src/api`). El seguimiento cada 10 s evita solapamientos (`_consultando`), se detiene al salir (`IAsyncDisposable`) o en estado terminal, y mantiene visible la diferencia entre aceptado/entregado y pagado (`Entregado · pago pendiente en caja`).
- **Productos bloqueados:** `TarjetaProducto` desactiva Agregar y muestra «Este plato ya no está disponible».
- **UI honesta según modo:** en `Modo = Api` desaparecen las etiquetas `DEMO` en cabecera, revisión, botón de confirmación, detalle y «Mis pedidos».

### 3. Pruebas y evidencias
- **Build Release:** 0 advertencias, 0 errores (`dotnet build POS-CAFETERIA-G.slnx -c Release -p:EnableWindowsTargeting=true --no-incremental`).
- **Pruebas automatizadas:** **372 / 372 en verde** (`SisRestaurant.Web.Tests`: **239/239**, incluyendo 16 pruebas nuevas en `EntregaTresApiTests.cs`; `SisRestaurant.Api.Tests`: **24/24**; `PosCafeteria.Tests`: **109/109**).
- **Prueba real en Chromium (`Modo = Api` contra `http://localhost:5205` con CORS):** 10 capturas optimizadas (móvil `390x844` y escritorio `1280x800`, 98 KB – 260 KB) y log con 0 errores de consola en `src/web/docs/evidencias/entrega-3/`.
- **Pendiente de entorno real:** pruebas contra API + MySQL vivo, caja POS autorizada y escaneo QR desde celular por HTTPS (no hay servidor MySQL ni entorno HTTPS/POS en el contenedor de desarrollo; desbloquea Alexander / entorno de pruebas).

---

## Fase 2 · Entrega 2 — Tercera revisión técnica del PR #32

Cierra los 4 puntos técnicos de la tercera revisión sobre `39ee678` (manteniendo 0 cambios fuera de `src/web/**` y `tests/SisRestaurant.Web.Tests/**`).

### 1. Qué se resolvió
- **Recuperación tras cerrar la pestaña (`page.close()` real en Chromium):** se verificó en navegador real (`/mesa/demo-envio-incierto`). Se documenta honestamente que en modo simulado el servidor vive en `sessionStorage` y se pierde al cerrar la pestaña (con la API real sobre MySQL en `main`, el pedido permanece en el servidor). `localStorage` ahora guarda solo metadatos no sensibles con vencimiento y **sin el token del QR en claro** (clave con hash SHA-256). El aviso (`AvisoTrasCierre`) y el bloqueo de reenvío solo se muestran cuando la referencia vigente coincide exactamente con la misma **mesa, atención y comensal** (`ClaveComensal`): si no se puede verificar la identidad al reabrir, no se atribuye ni bloquea solo por mesa (evitando fugas entre comensales en dispositivos compartidos). `DescartarAvisoTrasCierreAsync()` elimina únicamente la referencia del comensal actual y `LimpiarReferenciasDeMesaAsync()` queda separada para el cierre de atención en caja.
- **Errores al guardar en `PedidoServiceSimulado`:** `GuardarAsync()` usa `GuardarVerificadoAsync` y su resultado `bool` se verifica al registrar pedidos, registrar cobros y aplicar cambios de precio. Si falla, se revierte el estado en memoria (pedidos/cobros/contadores/cambios), no se muestra confirmación de éxito y `EnvioPedidoState` conserva la misma `Idempotency-Key` para reintentar sin duplicar.
- **Documentación alineada con `main` (PR #34 y #35):** actualizados `src/web/README.md`, `src/web/AVANCE.md`, `src/web/docs/CONTRATOS-PR32.md` y comentarios/mensajes desactualizados en `src/web`, con tabla clara de qué ya ofrece la API en `main`, qué sigue simulado y qué queda pendiente.
- **Evidencias dentro del repositorio:** 12 capturas optimizadas (`<300 KB`, 8 de la revisión anterior + 4 del cierre real de pestaña en `390x844` y `1280x800`) y log de la prueba en Chromium en `src/web/docs/evidencias/pr32/`.

### 2. Verificación (Linux, .NET SDK 10.0.405)
- `dotnet build POS-CAFETERIA-G.slnx -c Release -p:EnableWindowsTargeting=true`: **0 warnings, 0 errores**.
- `dotnet test POS-CAFETERIA-G.slnx -c Release -p:EnableWindowsTargeting=true`: **350/350 pruebas aprobadas** (`PosCafeteria.Tests` 109/109, `SisRestaurant.Api.Tests` 18/18, `SisRestaurant.Web.Tests` 223/223).
- Prueba real en Chromium (`puppeteer-core`): `page.close()` + nueva pestaña, dump de `localStorage` sin credenciales/tokens/platos, bloqueo de reenvío automático, aislamiento de nueva atención y 0 errores de consola.

---

## Fase 2 · Entrega 2 — Segunda revisión técnica del PR #32

**Rama:** `feature/fase-02-web-entrega-2` (actualizada con `git merge origin/main`, integrando los PR #34 y #35 del backend sin conflictos) · **Fecha:** 17/12/2026 (hora de Lima)
**Alcance:** solo `src/web/**` y `tests/SisRestaurant.Web.Tests/**` (0 archivos fuera de alcance respecto a `origin/main`).

### 1. Qué se resolvió
| Observación de Alexander | Qué se hizo |
|---|---|
| 1. Validación de sesiones en recuperación por idempotencia, consultas y listado | `PedidoServiceSimulado` valida `VerificarSesionAsync` **antes** de devolver un pedido por `Idempotency-Key` y en `ConsultarAsync` / `ListarPropiosAsync`. Si la sesión venció, la atención se cerró o el QR fue revocado, lanza `SesionPedidoInvalidaException` / devuelve `SesionInvalida` sin exponer datos. `MisPedidos` y `PedidoDetalle` muestran un aviso claro con **Volver a escanear el QR** y detienen el polling. |
| 2. Recarga de página vs. cierre completo del navegador | Se diferenció explícitamente la recarga (`sessionStorage` intacto) del cierre/reapertura (`sessionStorage` vacío). Se incorporó `IAlmacenLocal` (`localStorage`) guardando **solo** referencias mínimas con vencimiento (`VenceUtc`, sin platos, precios, observaciones ni datos personales) para recuperar la identidad del comensal y sus pedidos desde el servidor y avisar si quedó un envío en vuelo sin generar duplicados. |
| 3. Cierre del día operativo configurable por sucursal | Se eliminó el `04:00` fijo de la lógica de negocio (`BloqueosProductoDemo`). `ConfiguracionDiaOperativo` permite configurar zona horaria y hora de cierre por sucursal (desde `appsettings.json` y en `/demo`), soportando cierres antes y después de medianoche. `HastaFinDelDia` rehabilita automáticamente; `HastaHabilitacionManual` permanece bloqueado hasta retiro manual. |
| 4. Consistencia con `main` (PR #34 y #35) | Se integró `origin/main` (`344effa`) con merge limpio y se auditó `MesaEndpoints.cs`, `PedidoEndpoints.cs`, `001_central.sql` y `002_pedidos.sql`. El detalle de compatibilidad, diferencias (`salonId`, flujo en 2 pasos, `Cancelado`/`Finalizado`, `POST /carta/mesa`, CORS) y endpoints pendientes (`GET /pedidos`, `/disponibilidad`, bloqueos/cobros POS) quedó en `docs/CONTRATOS-PR32.md`. |

### 2. Verificación (Linux, .NET SDK 10.0.405)
| Comprobación | Resultado |
|---|---|
| `dotnet build POS-CAFETERIA-G.slnx -c Release --no-incremental -p:EnableWindowsTargeting=true` | Correcto, **0 advertencias, 0 errores** |
| `PosCafeteria.Tests` | 109 correctas, 0 fallidas |
| `SisRestaurant.Api.Tests` | 18 correctas, 0 fallidas |
| `SisRestaurant.Web.Tests` | **216 correctas**, 0 fallidas (196 anteriores + 20 nuevos casos en `RevisionPr32SegundaRevisionTests`) |

---

## Fase 2 · Entrega 2 — Correcciones de la revisión técnica del PR #32

**Rama:** `feature/fase-02-web-entrega-2` (la misma del PR #32), commits nuevos encima de `efb2de2` sin reescribir nada · **Fecha:** 17/12/2026 (hora de Lima)
**Estado:** preparada en local; se publica con `git push` a la misma rama para que el PR #32 se actualice. Sin PR nuevo y sin merge.
**Alcance:** solo `src/web` y `tests/SisRestaurant.Web.Tests`. No se tocaron dominio, infraestructura, presentación, API, migraciones ni contratos compartidos.

Commits: `2c16cfc` feat(web): correcciones de sesiones, aislamiento, idempotencia, bloqueos y modalidades de pago · `8f5f7b5` test(web): pruebas completas de los 25 escenarios de la revisión técnica · docs(web): este documento, `README.md` y `docs/CONTRATOS-PR32.md`.

### 1. Qué se corrigió
| Observación de Alexander | Qué se hizo |
|---|---|
| Identidad de la mesa vs. sesión de atención | `ContextoMesa` separa `ClaveMesa` (sede + salón + mesa), `Clave` (+ `SesionMesaId`) y `ClaveComensal` (+ `SesionComensalId`). `MesaServiceSimulado` mantiene **una atención abierta por mesa** y registra a cada comensal; se puede cerrar la atención (caja), revocar/reactivar el QR y vencer la sesión. Mesa 5 del Salón principal, de la Terraza (`demo-terraza-m05`) y de la Sede Norte son mesas distintas. |
| Comensales, carritos y pedidos propios | Un carrito por comensal (`CarritoState.ComensalId`). `IPedidoService.ListarPropiosAsync` y `ObtenerAsync` solo devuelven pedidos de la misma sede, mesa, atención y comensal. Varias rondas por comensal. Una atención nueva no hereda carrito, historial ni envíos pendientes. |
| Sesión vigente | El servidor simulado comprueba que la atención sea la vigente de la mesa y que el comensal esté registrado (`VerificarSesionAsync`); si no, rechaza con mensaje claro (QR revocado, sesión vencida, atención cerrada) y **Volver a escanear**. |
| Reintentos al cambiar de contexto | Pendientes guardados por contexto completo (`sisweb.envio-pendiente:{ClaveComensal}` + índice). Solo se reintenta solo el de la atención y comensal actuales; los demás se muestran aparte en Mis pedidos y se verifican a pedido, sin crear otro pedido. La clave antigua de la entrega 2 se migra. |
| Errores de `sessionStorage` | `AlmacenSeguro` captura los errores de JS interop (modo privado, cuota, bloqueado): la app sigue y avisa con un banner. Si la clave de reintento no se puede guardar **y releer**, no se envía (`SinRespaldo`) y el carrito se conserva. |
| Misma clave y borrado del pendiente | Se reutiliza la misma `Idempotency-Key` mientras el resultado sea incierto; el pendiente se borra solo después de guardar y comprobar el pedido registrado. |
| Autorización al recuperar | Recuperar por clave exige la misma sesión de mesa y comensal (si no, `NoAutorizado` sin datos). |
| Doble clic | Bloqueo tomado antes de cualquier espera + botón deshabilitado. |
| Pendiente de verificación | Aviso «Estamos verificando tu pedido» con referencia, también tras recargar o perder la conexión; reintento automático solo en el mismo contexto. |
| Bloqueos por sede | `BloqueosProductoDemo`: temporal, hasta fin del día operativo (04:00 de Lima), hasta habilitación manual y oculto en la carta. Agotado con etiqueta y sin botón de agregar; oculto no aparece. |
| Actualización sin recargar | `MonitorDisponibilidad` (aviso del simulador + consulta cada 20 s con la pestaña visible, `IAsyncDisposable`); detecta platos del carrito que dejan de estar disponibles y avisa con un toast. |
| Retirar solo los afectados | Botón por plato y **Retirar solo los no disponibles**; el resto se conserva y el total se recalcula. Se revalida antes de confirmar. |
| Motivo interno | Nunca llega al cliente: mensaje fijo *«Este plato ya no está disponible. Lo sentimos, [nombre] se ha agotado por hoy…»*. |
| Pedidos aceptados | Un bloqueo no cambia pedidos ya aceptados (prueba dedicada). |
| Alternativas | Hasta 3 platos disponibles de la misma categoría, con el precio más parecido, en el carrito, la revisión y el detalle. |
| Modalidades de pago | `ModalidadPago`: Individual, Agrupado, MesaCompleta y Online (deshabilitado). Caja simulada en `/demo`: entregado con pago pendiente, pagado individual, agrupado o mesa completa, nuevas rondas tras pagar y segundo cobro rechazado (`YaCobrado`). El pago ya no avanza solo con el tiempo. |
| «c/u» suelto en el cambio de precio | La línea dice *Precio por unidad: S/ 16.50 → S/ 18.50* y no se corta (carrito y revisión). |

### 2. Qué sigue simulado
| Parte | Simulación |
|---|---|
| Atenciones y comensales (`POST /mesa/validar`) | `MesaServiceSimulado` en `sessionStorage`. Confía en los identificadores que manda el navegador: el piloto real necesita un comensal firmado por la API. |
| Pedidos, estados y cobros | `PedidoServiceSimulado`. Los estados del pedido avanzan por tiempo; el cobro lo registra el simulador del local. Nada llega al POS. |
| Bloqueos de productos | `BloqueosProductoDemo` + `/demo`. |
| Notificación de disponibilidad | Aviso en memoria + consulta periódica; sin SignalR/SSE. |

Contratos propuestos: `docs/CONTRATOS-PR32.md`. Respuesta a las 12 preguntas: comentario del PR #32.

### 3. Necesita acuerdo
1. Con Alexander: endpoints de mesa, pedidos, disponibilidad y cobros; firma del comensal; tablas de atención, comensal, bloqueos, cobros y clave de idempotencia; si un bloqueo sube `VersionCarta`.
2. Con César: cerrar la atención, bloquear/habilitar platos, registrar cobros por modalidad y aceptar/rechazar pedidos desde el POS.
3. Con el equipo: hora de cierre del día operativo por sede (la web propone 04:00).

### 4. Verificación (Linux, .NET SDK 10.0.405)
| Comprobación | Resultado |
|---|---|
| `dotnet build POS-CAFETERIA-G.slnx -c Release --no-incremental -p:EnableWindowsTargeting=true` | Correcto, **0 advertencias, 0 errores** |
| `PosCafeteria.Tests` | 109 correctas, 0 fallidas |
| `SisRestaurant.Api.Tests` | 16 correctas, 0 fallidas |
| `SisRestaurant.Web.Tests` | **196 correctas**, 0 fallidas (158 anteriores + 38 nuevas en `RevisionPr32Tests.cs`, con los 25 escenarios) |
| Recorrido en Chrome headless (390×844 y 1280×800) sobre la web publicada | 76 comprobaciones correctas, 0 problemas: comensal y atención, bloqueos agotado/oculto sin recargar, aviso amable y alternativas, retirar solo el afectado, cambio de precio sin «c/u», almacenamiento bloqueado sin envío, pendiente de otra atención sin reintento, nueva atención, dos comensales, cobro individual y de mesa completa, segundo cobro rechazado, QR revocado, sin scroll horizontal, sin errores de consola |

**No verificado:** Windows, Edge, Firefox, Safari ni un celular real; integración con la API real y el POS.

---

## Fase 2 · Entrega 2 — Pedidos (carrito, revisión de precios, envío y consulta)

**Rama:** `feature/fase-02-web-entrega-2`, creada desde `main` de `krialex123/SIS-Restaurant` en `8f9f89b` (fusión del PR #31) · **Fecha:** 15/12/2026 (hora de Lima)
**Estado:** preparada en local; se publica con un PR nuevo hacia `main` (sin merge hasta la revisión).
**Alcance:** solo `src/web` y `tests/SisRestaurant.Web.Tests`. No se tocaron contratos compartidos, migraciones, API, base de datos, POS, Dockerfile ni CI.

### 1. Qué se hizo (pedido de la revisión del PR #31)
| Pedido de Alexander | Qué se hizo |
|---|---|
| Integración con los contratos definitivos de la API | **No hay contratos definitivos publicados.** Se revisó `feature/fase-02-backend` (`835af94`, incluye `8f9f89b`): agrega `CentralDbContext` (lectura de la vista `CartaPublicada` con `VersionCarta` long), `TokenMesa` (hash SHA-256 del token del QR) y scripts MySQL/SQLite, pero **ningún endpoint** de pedidos, sesiones ni validación de mesa, y no existen tablas de sesión, pedido, detalle ni historial. Por eso la web define un puerto `IPedidoService` con un adaptador **simulado** y deja el contrato como **propuesta** en `Models/PedidoDtos.cs`. |
| Sesiones de mesa y comensal | `ContextoMesa.SesionMesaId` (opcional, para leer contextos de la entrega 1) lo entrega el QR simulado; `SesionComensalId` lo genera el navegador y se guarda en la sesión. Ambos viajan en la solicitud y el servidor simulado solo muestra pedidos de la misma mesa, sesión de mesa y comensal. Un contexto sin sesión de mesa pide volver a escanear. |
| Confirmación de cambios de precio | La revalidación ya no cambia el precio en silencio: `ItemCarrito.PrecioAnterior` guarda el precio visto (se conserva al recargar). Carrito y revisión muestran *anterior → nuevo*; enviar queda bloqueado (`CambiosDePrecioSinConfirmar`) hasta pulsar **Acepto los precios nuevos**. Si el servidor responde que la carta cambió, no registra nada y la web revalida y vuelve a pedir confirmación sin borrar el resto. |
| Registro y seguimiento de pedidos | `EnvioPedidoState`: clave de reintento guardada antes de enviar, envío incierto («Estamos verificando tu pedido») con reintento que no duplica, también tras recargar; no se inicia otro envío mientras tanto. `/pedidos` y `/pedido/{id}`: número, hora, importe validado, estado del pedido y del pago separados, seguimiento cada 10 s con la pantalla visible que se detiene al terminar o al salir, rechazo con motivo, **Editar una copia** y **Volver a pedir** (nunca envían solos). |
| Revalidar la disponibilidad antes de confirmar | Al pulsar **Confirmar y enviar** se vuelve a leer la carta **sin caché** (`ICatalogoService.ObtenerCartaSinCacheAsync`; el adaptador de la API se salta su caché de 30 s). Restaurante no disponible, agotados, sin conexión o precios no aceptados bloquean el envío y conservan el carrito. El servidor simulado vuelve a validar QR, sesión, versión de carta, disponibilidad, cantidades, textos y medio de pago, y recalcula el total. |

Además: comentario general del pedido (140 caracteres, se rechaza si se pasa), revisión final con sede, salón, mesa, detalle, total y pago en caja, y casos de prueba nuevos del QR: `demo-envio-incierto` (mesa 6), `demo-caja-rechaza` (mesa 7) y `demo-cambia-precio` (mesa 8).

**Reglas aprobadas que se mantienen:** máximo 20 por línea sin recortar (también al copiar un pedido: 19 + 5 se rechaza y quedan 19); observación de 140; no confirmar si el restaurante no está disponible; conservar el carrito y bloquear si falla la revalidación; no adoptar en silencio un carrito antiguo de otra mesa; `CartaDto.Version` long; pago en línea deshabilitado (el servidor simulado también lo rechaza); pago en caja.

### 2. Qué sigue simulado
| Parte | Por qué |
|---|---|
| `POST /api/v1/public/pedidos` y `GET /api/v1/public/pedidos/{id}` | No existen. `PedidoServiceSimulado` hace de servidor en el navegador (sessionStorage): no hay pedidos, ventas ni pagos reales y **nada llega al POS**. |
| Estados del pedido y del pago | Avanzan por tiempo (`PasoEstadoSimuladoSegundos`, 15 s): Enviado → Aceptado → En preparación → Listo → Entregado → pago registrado. En la mesa 7 caja rechaza. No los cambia ninguna caja real. |
| `SesionMesaId` / `SesionComensalId` | Propuesta. En el piloto real los emitiría la API al validar el QR. |
| Cambios de precio y agotados de la mesa 8 | `AjustesCartaDemo` cambia la carta simulada de la sede (solo con `Modo = Simulado`). |
| Validación del QR y carta por sede | Igual que en la entrega 1. |

### 3. Contrato propuesto (para acordar con Alexander antes de fijar nombres o códigos)
```
POST /api/v1/public/pedidos
Authorization: (token o sesión validada del QR)
Idempotency-Key: 3f2c…  (una por confirmación; misma clave + mismo contenido = mismo pedido)
{ "sesionMesaId": "…", "sesionComensalId": "…", "versionCarta": 7, "medioPago": "caja",
  "comentario": "Traer dos cubiertos",
  "lineas": [ { "productoId": "51e46e72-…", "cantidad": 1, "observacion": "Sin cebolla" } ] }

201/200 → { "id", "numero", "sucursalId", "sede", "mesaNumero", "registradoUtc", "moneda", "total",
            "medioPago", "estado", "estadoPago", "motivoRechazo", "comentario",
            "lineas": [ { "productoId", "nombre", "cantidad", "precioUnitario", "observacion" } ] }
409 carta cambiada → { "cambios": [ { "productoId", "nombre", "precioNuevo", "disponible" } ] }
409 misma clave con otro contenido · 401/403 sesión o QR no válidos · 422 reglas · 423 restaurante cerrado

GET /api/v1/public/pedidos/{id}   (solo pedidos de la misma sesión de mesa y comensal; si no, 404)
```
Estados propuestos: pedido `Enviado | Aceptado | EnPreparacion | Listo | Entregado | Rechazado`; pago `PendienteEnCaja | Pagado`. La solicitud **no lleva precios**: el servidor recalcula el total con la carta vigente y guarda el precio histórico por línea.

### 4. Necesita acuerdo con Alexander (no se puede cerrar desde la web)
1. Nombres de campos, códigos de error y forma de la autorización de `POST /pedidos` y `GET /pedidos/{id}`.
2. Cómo se abre y cierra la **sesión de mesa** y quién emite la **sesión de comensal** (la web hoy la genera).
3. Tablas de sesión, pedido, detalle con precio histórico y comentario, historial de estados y clave de reintento (pendientes en la guía).
4. Si la disponibilidad cambia la `VersionCarta` o solo el indicador `Disponible`; la web soporta ambos.
5. Vencimiento de un pedido que caja no recibe y qué ve el cliente si el POS está desconectado (la guía propone pausar nuevas solicitudes).
6. Con César: recepción en el POS (aceptar/rechazar con motivo, recuperar pendientes al reiniciar, buscar por mesa o número, registrar el cobro). La web ya muestra esos estados, pero hoy los simula.

### 5. Verificación (Linux, .NET SDK 10.0.405)
| Comprobación | Resultado |
|---|---|
| `dotnet build POS-CAFETERIA-G.slnx -c Release --no-incremental -p:EnableWindowsTargeting=true` | Correcto, **0 advertencias, 0 errores** |
| `PosCafeteria.Tests` | 109 correctas, 0 fallidas |
| `SisRestaurant.Api.Tests` | 16 correctas, 0 fallidas |
| `SisRestaurant.Web.Tests` | **158 correctas**, 0 fallidas (120 de la entrega 1 sin cambios + 38 nuevas en `EntregaDosTests.cs`) |
| Recorrido en Chrome headless (390×844 y 1280×800) sobre la web publicada | 50 comprobaciones correctas, 0 problemas: revisión final, envío, seguimiento hasta pago registrado, recuperación tras recargar, envío incierto sin duplicar, cambio de precio y agotado, rechazo y copia, pago en línea deshabilitado, sin scroll horizontal, sin errores de consola |

**No verificado:** Windows, Edge, Firefox, Safari ni un celular real; integración con la API real y el POS (no existen los endpoints).

### 6. Siguiente
Entrega 3 (validación): cuando Alexander publique los contratos, crear `Services/Api/PedidoServiceApi.cs` detrás del mismo `IPedidoService` y activarlo en `AdaptadoresWeb`; probar con César el recorrido de la guía (mesa 5 en dos sedes, aceptar y rechazar, 19 + 5, corte de conexión y reinicio del POS, entregar sin cobrar y cobrar en caja).

---

## Fase 2 · Entrega 1 — Carta y QR

**Rama:** `feature/fase-02-web`, creada desde `main` de `krialex123/SIS-Restaurant` en `c31f9aa` (fusión del PR #30) · **Fecha:** 15/12/2026 (hora de Lima)
**Estado:** fusionada en `main` con el PR #31 (`8f9f89b`). Las correcciones de la revisión técnica de Alexander se hacen sobre la misma rama (ver sección 6).
**Alcance:** solo `src/web` y `tests/SisRestaurant.Web.Tests`. No se tocaron contratos compartidos, migraciones, API, POS, Dockerfile ni CI.

### 1. Qué se hizo
- **Acceso por QR:** `/mesa/{token}` valida el QR y muestra sede, salón y mesa antes de entrar. Sin registro del comensal. La cabecera muestra `Sede · Mesa` y la carta repite los tres datos.
- **Errores de QR:** inválido, revocado, sesión vencida y sin conexión, cada uno con su mensaje. En todos se borra la mesa de la sesión (no se puede enviar) y se ofrece **Volver a escanear**; sin conexión también ofrece **Reintentar**.
- **Sesión con vencimiento:** `ContextoMesa.VenceUtc`. Con la sesión vencida la carta se puede mirar, pero el botón de confirmar se deshabilita y se vuelve a comprobar al hacer clic. Un contexto guardado por la Fase 1 (sin sede) obliga a escanear de nuevo.
- **Sesión y carrito separados por mesa:** el carrito guarda la mesa dueña (sede + mesa). Cambiar de local o de mesa empieza un carrito nuevo y lo avisa; volver a escanear la misma mesa lo conserva.
- **Carta por sede:** búsqueda por nombre (sin tildes ni mayúsculas) combinada con el filtro de categoría; imagen con ilustración de respaldo si no hay URL o no carga; descripción; precio en S/. Los platos no publicados no aparecen (ni en búsqueda, detalle o carrito); los agotados se ven y no se pueden agregar.
- **Adaptadores reales y simulados separados:** `Services/Api/CatalogoServiceApi.cs` (el mismo de la Fase 1, ahora con caché por sede) y `Services/Simulado/` (`CatalogoServiceSimulado`, `MesaServiceSimulado`, `SedesDemo`). `AdaptadoresWeb` los elige según `appsettings.json` y publica `EstadoIntegracion`, que la interfaz usa para los avisos.
- **Datos demo de dos sedes:** Centro (`carta-demo.json`, chaufa S/ 22, Pachamanca no publicada) y Norte (`carta-demo-norte.json`, chaufa S/ 25, Lomo saltado agotado, Picarones no publicados), como el ejemplo de la guía.
- Se conserva la regla aprobada en la Fase 1: **máximo 20 unidades por línea**, y pasarse se rechaza sin cambiar la cantidad.

### 2. Qué sigue simulado
| Parte | Por qué |
|---|---|
| Validación del QR (`POST /api/v1/public/mesa/validar`) | El endpoint **no existe**. La forma de `ContextoMesa` (sucursal, sede, mesa, salón, número, vencimiento) es una **propuesta**. |
| Carta por sede | La API de demostración devuelve una sola carta y no recibe la sede. Con `Modo = Api` se muestra esa carta para cualquier sede. |
| Campo `publicado` | Opcional en la web y por defecto `true`; la API no lo envía. |
| Confirmación del pedido | Sigue siendo local (`DEMO-0001`). `POST /pedidos` y `GET /pedidos/{id}` son propuestas de la entrega 2. |

### 3. Verificación (Linux, .NET SDK 10.0.405)
| Comprobación | Resultado |
|---|---|
| `dotnet build POS-CAFETERIA-G.slnx -c Release --no-incremental -p:EnableWindowsTargeting=true` | Correcto, **0 advertencias, 0 errores** |
| `PosCafeteria.Tests` | 109 correctas, 0 fallidas |
| `SisRestaurant.Api.Tests` | 14 correctas, 0 fallidas |
| `SisRestaurant.Web.Tests` | **89 correctas**, 0 fallidas (47 en la Fase 1, 42 nuevas) |
| Recorrido en Chrome headless (390×844 y 1280×800) | 0 problemas: sede/salón/mesa, búsqueda, no publicados, agotados, cambio de sede con carrito nuevo, 4 errores de QR, sesión vencida, volver a escanear, sin scroll horizontal, sin errores de consola |

**No verificado:** Windows, Edge, Firefox, Safari y un celular real; el proyecto WPF se compiló en Linux con `EnableWindowsTargeting`, no se ejecutó. `Modo = Api` se probó con pruebas unitarias (servidor falso), no contra la API en ejecución.

### 4. Para acordar con Alexander
1. Contrato de `POST /api/v1/public/mesa/validar`: ¿devuelve sucursal, nombre de sede, salón, mesa, número y vencimiento de sesión como `ContextoMesa`? ¿Qué códigos usa para inválido, revocado y vencido (p. ej. 404, 410, 401)?
2. ¿Cómo recibe `GET /carta` la sede: por la sesión validada (cabecera o token) o por parámetro? Hoy la web no envía nada para no inventar.
3. ¿La carta incluirá `publicado` o la vista CartaPublicada ya filtra los no publicados?
4. Duración de la sesión de mesa (la demo usa 2 h) y si puede renovarse.
5. ~~`VersionCarta`: BIGINT en MySQL frente a `int` en el DTO web.~~ Resuelto en la revisión del PR #31: `CartaDto.Version` es `long`.
6. CORS para la web o API que sirva la web publicada.

### 5. Siguiente
Entrega 2 (pedidos): envío con clave de reintento, revisión de precios, consulta del pedido; coordinar con César la recepción en el POS. Ver también los pendientes de la sección 6.

### 6. Cambios por la revisión técnica del PR #31 (Fase 2, entrega 1)

Revisión de Alexander: el avance cumple el alcance de la entrega 1; antes de integrar pide las correcciones siguientes. Se hicieron sobre `feature/fase-02-web`, encima de `3a34aa3` (lo publicado en el PR), sin merge y sin otro PR.

| Punto de la revisión | Qué cambió |
|---|---|
| 1. `CartaDto.Version` de `int` a `long` | `Models/CartaDtos.cs`: `long Version`, igual que `VersionCarta` BIGINT de MySQL y `long VersionCarta` del backend. Los JSON demo siguen leyéndose. |
| 2. Bloquear la confirmación si `RestauranteDisponible` es falso | Nueva regla `ReglasConfirmacion` (`Services/ReglasConfirmacion.cs`): con la carta vigente en `restauranteDisponible: false` el botón **Confirmar pedido DEMO** queda deshabilitado, el panel muestra «Restaurante no disponible» y el carrito se conserva. La carta se puede seguir mirando. |
| 3. Conservar el carrito y bloquear si no se puede revalidar | Nuevo `RevalidacionCartaState` (`Services/RevalidacionCartaState.cs`), compartido por carta, detalle, panel lateral y `/carrito`. Si la consulta de la carta falla (sin red, error HTTP, JSON inválido o tiempo agotado) el carrito **no se toca** y la confirmación queda bloqueada («Sin conexión»). Antes de la primera consulta también se bloquea («Revisando la carta y los precios…»). |
| 4. Reintentar después de recuperar la conexión | **Reintentar** en el carrito, en el panel lateral y en la carta (si falló la carga inicial, o como aviso sobre la última carta leída). Un reintento exitoso resincroniza precios y disponibilidad y desbloquea solo si las demás condiciones se cumplen (mesa vigente, restaurante disponible, sin agotados, carrito validado). Si llega tarde la respuesta de una consulta anterior, se ignora. |
| 5. Pago online deshabilitado sin pasarela | `MediosPago.PasarelaOnlineHabilitada` = `false` y `MediosPago.EstaHabilitado`. El radio «En línea» se ve deshabilitado con la etiqueta «Próximamente»; `EstablecerMedioPago("online")` se ignora; un `"online"` guardado en la sesión **no se restaura** (queda «En caja»); la confirmación demo exige un medio habilitado. |
| 6. Carrito antiguo sin mesa | Ya **no se adopta en silencio**. Si tiene productos se conserva, pero queda *pendiente de validar*: no se asocia a la mesa nueva ni se puede confirmar hasta que la persona elija **Usar en esta mesa** o **Empezar uno nuevo** (en la bienvenida del QR y en el carrito/panel). Si está vacío, se asocia a la mesa directamente. Volver a escanear la mesa dueña lo conserva; cambiar de mesa o local sigue empezando uno nuevo. |
| 7. Pruebas unitarias | 31 pruebas nuevas en `RevisionPr31Tests.cs` (`VersionCartaTests`, `RevalidacionCartaTests`, `PagoOnlineTests`, `CarritoAntiguoTests`). Se reemplazó `CarritoDeLaFase1_SinMesa_SeAdopta` y se ajustaron 2 pruebas de la Fase 1 que elegían pago en línea. Total web: **120**. |
| 8. Evidencia de pruebas web del último commit | Va en el paquete de la revisión (`evidencia/`): compilación de la solución y `dotnet test` de POS, API y web sobre el commit final. |
| 9. Capturas móvil y escritorio | 390×844 y 1280×800: pago en línea deshabilitado, restaurante no disponible (carta y carrito), sin conexión con Reintentar y reintento exitoso (carrito y carta), carrito antiguo pendiente (bienvenida y carrito), validado y confirmación DEMO con pago en caja. |

**Cómo quedó la validación del carrito antiguo (decisión de diseño):**
- El carrito guarda dos claves: `MesaClave` (mesa **dueña**, solo cuando está validado) y `MesaAtencion` (mesa del último QR válido). Un carrito con productos y `MesaClave` distinta de la mesa actual está `PendienteDeValidar`.
- La decisión es explícita y se guarda en `sessionStorage`: recargar la página no la adopta (el `AsignarMesa` que hace `MainLayout` al recargar respeta el pendiente).
- Si la persona vacía el carrito pendiente, pasa a ser de la mesa actual: al agregar algo nuevo no vuelve a pedir validación.
- Si con un carrito pendiente se escanea otra mesa, sigue conservado y pendiente (no se borra sin preguntar).
- `CarritoState.ConfirmarDemo` también se niega a confirmar un carrito pendiente, aunque se llame sin pasar por la interfaz.
- Mientras está pendiente se pueden seguir agregando productos; la confirmación sigue bloqueada hasta validarlo.

**Sigue igual:** máximo 20 unidades por línea; la demo no crea pedidos ni pagos reales; el QR sigue simulado.

**No se tocó:** contratos compartidos, migraciones, API, POS, Dockerfile ni CI.

#### Pendiente para la entrega 2 (consideraciones de la revisión, no implementadas)
- **`SesionMesaId` y `SesionComensalId`** para diferenciar atenciones de una misma mesa. Hay que acordar antes el contrato con el responsable del backend; la web no inventa esos campos. Cuando existan, la validación del carrito anterior podrá basarse en la sesión de mesa en lugar de la clave sede + mesa.
- **Cambio de precios:** avisar al cliente cuando cambie un precio del carrito y pedir una nueva confirmación. Hoy la revalidación actualiza el precio en silencio y el backend valida el total.
- **Estados del pedido y del pago separados.**
- **Simulaciones identificadas** (`MesaServiceSimulado`, `CatalogoServiceSimulado`, confirmación `DEMO-0001`) hasta tener los endpoints definitivos.
- Corresponde al backend: contratos definitivos, validación real del QR, persistencia en MySQL, CORS y sincronización con SQLite.

---

# Historial — Fase 1

**Rama:** `feature/fase-01-web` (publicada en el fork `enriquezg05-lgtm/SIS-Restaurant`, PR #30 hacia `krialex123/SIS-Restaurant`) · **Fecha:** 15/12/2026 (hora de Lima)
**Alcance:** días 3 a 5 del plan — prototipo web **simulado**, sin tocar el backend ni el POS.

## 1. Qué se hizo

### Día 3 — Proyecto y modelos
- Proyecto Blazor WebAssembly `src/web/SisRestaurant.Web` (net10.0), agregado a `POS-CAFETERIA-G.slnx`; respeta `Directory.Build.props` (nullable, `TreatWarningsAsErrors`) y `.editorconfig` (LF, namespaces de archivo).
- Modelos alineados con el contrato real `GET /api/v1/public/carta` (`CartaDto`, `CategoriaDto`, `ProductoDto` con Guid, PEN, `disponible`).
- `ICatalogoService` con `CatalogoServiceSimulado` (JSON en `wwwroot/demo/carta-demo.json`: 4 categorías, 12 productos, 2 no disponibles) y `CatalogoServiceApi` (lista, no requerida todavía; se activa con `Modo = Api`).
- Contexto de mesa simulado (`/mesa/{token}`, tokens `demo-m01`…`demo-m05`) que se conserva al navegar.

### Día 4 — Carta, detalle y carrito
- `/carta` mobile-first, cuadrícula en escritorio y panel de carrito lateral desde 1024 px; filtro por categorías; esqueleto de carga; productos no disponibles con botón deshabilitado.
- `/producto/{id}` con cantidad y observación (máx. 140).
- `/carrito` con +/−, quitar, subtotal decimal en S/, estado vacío y persistencia en `sessionStorage` (tolera datos corruptos y productos que ya no están disponibles).

### Día 5 — Confirmación y pulido
- `/confirmacion` marcada **DEMO** (código `DEMO-0001`, medio de pago "Pago en caja/en línea (DEMO)"); no se llama a ningún endpoint de pedidos ni pagos.
- Diseño de los bocetos v2 (tokens y animaciones), con rojo del POS intercambiable (`?tema=pos`); las animaciones respetan `prefers-reduced-motion`.
- README en `src/web/README.md`.

## 2. Verificación (Linux, .NET SDK 10.0.100)

| Comprobación | Resultado |
|---|---|
| `dotnet build POS-CAFETERIA-G.slnx -c Release --no-incremental -p:EnableWindowsTargeting=true` | Correcto, **0 advertencias, 0 errores** |
| Pruebas `PosCafeteria.Tests` (existentes) | 109 correctas, 0 fallidas |
| Pruebas `SisRestaurant.Api.Tests` (existentes) | 14 correctas, 0 fallidas |
| Pruebas `SisRestaurant.Web.Tests` (nuevas) | 40 correctas, 0 fallidas (47 tras la revisión del PR #30, ver sección 6) |
| `dotnet publish` de la web + recorrido completo contra el resultado publicado | Sin errores de consola |
| Recorrido automático (Chrome headless, 390×844 y 1280×800, tema normal y POS) | 0 problemas: sin scroll horizontal, filtro, agotado, persistencia al recargar, marcas DEMO |
| Contraste de pares de color (WCAG) | Todos ≥ 4,5:1 (mínimo 4,83:1 en tema POS) |

Capturas: `fase-01-web/capturas-prototipo/` (carta, producto, carrito, confirmación; móvil y escritorio; `tema-pos-*` para el rojo del POS).

**No verificado:** Windows/Edge/Firefox/Safari y Chrome en un Android real (solo Chrome headless en Linux); el proyecto WPF se compiló en Linux con `EnableWindowsTargeting`, no se ejecutó.

## 3. Decisiones y desvíos
- **Pruebas con xUnit simple, sin bUnit**: evita una dependencia nueva; la lógica está en servicios/estado y las pantallas se validaron con el recorrido automático. Se puede agregar bUnit si el equipo lo aprueba.
- Las páginas se llaman `PaginaMesa` y `PaginaCarrito` (las rutas no cambian) para no chocar con las propiedades inyectadas `Mesa`/`Carrito`.
- Paquetes de la web en **10.0.16**: la 10.0.14 arrastra `Microsoft.Extensions.Validation` con una vulnerabilidad conocida (NU1903, error por `TreatWarningsAsErrors`).
- JSON demo en `wwwroot/demo/` y no en `data/`, porque `.dockerignore` excluye `**/data/`.
- En escritorio el detalle del producto es una página (no un modal).
- Las imágenes son emojis provisionales por nombre de producto (`imagenUrl` aún no se usa).
- `MedioPago` "caja"/"en línea" y `ContextoMesa` son **supuestos** de la web, marcados como tales en el código.
- `Dockerfile` y `ci.yml` **no se modificaron**: el job Docker solo corre los proyectos de prueba listados, así que las pruebas de la web correrían solo en el job de Windows.

## 4. Pendiente
- Prueba real en Chrome Android y en Edge/Firefox de escritorio.
- Conectar `CatalogoServiceApi` cuando la API tenga CORS o sirva la web.
- Validación de mesa y creación de pedidos reales (`POST /api/v1/public/mesa/validar`, `POST /api/v1/public/pedidos`) cuando el contrato esté definido.
- Imágenes reales de producto.
- Segunda revisión del PR #30 (ver sección 6).

## 5. Preguntas para Alexander
1. ¿Autorizas los issues #16 y #17 para esta parte, y puedo tomarlos?
2. ¿Te parece bien `src/web` y la rama `feature/fase-01-web`?
3. ¿Aprueban bUnit para pruebas de componentes?
4. ¿Agregamos `SisRestaurant.Web.Tests` al job Docker del CI (cambia `Dockerfile`/`ci.yml`)?
5. ¿La API habilitará CORS para la web, o la API servirá la web publicada?
6. Contrato de mesa: ¿cómo se valida el token (`mesa/validar`) y qué devuelve (número, salón, sesión)?
7. Contrato de pedido y medios de pago (¿"caja"/"online" o catálogo propio?).
8. ¿Alineamos la paleta con el rojo del POS (ya intercambiable con `?tema=pos`)?
9. ¿`imagenUrl` será una URL absoluta o relativa a la API? ¿Las categorías traerán orden?

## 6. Cambios por la revisión del PR #30

Comentario del Git Master: completar la descripción del PR, actualizar la documentación, corregir el carrito al superar la cantidad máxima, agregar prueba unitaria y adjuntar evidencia de compilación y pruebas.

- **Error encontrado:** `CarritoState.Agregar` (misma línea ya en el carrito) y `CambiarCantidad` recortaban en silencio a 20 con `Math.Min`. Agregar 10 a una línea con 15 dejaba 20 y se mostraba «agregado», aunque se sumaban 5 y no 10.
- **Corrección:** superar 20 por línea se **rechaza sin cambiar el carrito** y se informa. `Agregar` devuelve `ResultadoAgregar.CantidadMaximaSuperada` (también para una línea nueva con más de 20); `CambiarCantidad` ahora devuelve `ResultadoCambio` (`Cambiado`, `Quitado`, `CantidadMaximaSuperada`, `NoEncontrado`). Menor que 1 al agregar sigue siendo `CantidadInvalida`.
- **Interfaz:** carta, detalle y carrito muestran «Máximo 20 unidades por producto» en un aviso rojo (no el de éxito). En el detalle la persona se queda en la página; en el carrito el botón + sigue deshabilitado en 20 y la línea muestra el mensaje.
- **Pruebas (47 en total, 7 más):** rechazo en línea existente (15 + 10 queda en 15 y no cambia el subtotal), rechazo con 20 + 1, rechazo sin notificar cambios, `CambiarCantidad` por encima del máximo y con 20 exactos, línea nueva con 21, normalización al restaurar una cantidad alterada (99 → 20) y texto del mensaje. Se reemplazó la prueba que daba por bueno el recorte.
- **Documentación:** `src/web/README.md` (reglas del carrito, mensajes, pruebas) y este archivo.
- **Evidencia:** `fase-01-web/evidencia-revision/` (salida completa de compilación y pruebas en texto y en imágenes; capturas del mensaje en 390×844 y 1280×800).
- **Sin cambios:** Dockerfile/CI y la conexión con la API se coordinan con el responsable del backend.
