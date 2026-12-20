# Contratos reales, auditoría contra `main` (PR #36, #37 y #38) y matriz de validación — Fase 2 · Entrega 3

> **Estado (19/12/2026 · Entrega 3):** rama `feature/fase-02-web-entrega-3` creada desde `origin/main` (`74b7b6c`). Se conectaron los 3 adaptadores HTTP reales (`MesaServiceApi`, `CatalogoServiceApi`, `PedidoServiceApi`) en `src/web/Services/Api/` sin modificar ningún archivo fuera de `src/web/**` y `tests/SisRestaurant.Web.Tests/**`.

---

> Actualización posterior al PR #39. La validación ya entrega `salonId` y la apertura de sesión distingue 400, 404, 410 y 403. Los hallazgos 1 y 2 de la sección 3 reflejan el estado anterior. Consultar el [contrato vigente y los límites de solicitudes](../../../docs/arquitectura/integracion-carta-pedidos.md).

## 1. Auditoría real de `src/api` en `main` (`74b7b6c`)

| Endpoint en `src/api` | Archivo | Contrato verificado | Adaptador en `src/web` |
|---|---|---|---|
| `POST /api/v1/public/mesa/validar` | `MesaEndpoints.cs` | Body `{"token":"<64-hex>"}`. `200` `{ token, sucursalId, sede, mesaId, salon, numero, venceUtc }`. `400/404 qr_invalido`, `410 qr_revocado`. | `MesaServiceApi` |
| `POST /api/v1/public/mesa/sesion` | `PedidoEndpoints.cs` | Body `{"token":"<64-hex>"}`. `200` `{ sesionMesaId, sesionComensalId, token, venceUtc }`. `400` vacío, `403 mesa_no_habilitada`. | `MesaServiceApi` |
| `POST /api/v1/public/carta/mesa` | `MesaEndpoints.cs` | Body `{"token":"<64-hex>"}`. `200` `{ sucursalId, version (long), moneda, restauranteDisponible, categorias, productos }`. `400/404 qr_invalido`, `410 qr_revocado`. | `CatalogoServiceApi` |
| `POST /api/v1/public/pedidos` | `PedidoEndpoints.cs` | Headers `Authorization: Bearer <token>`, `Idempotency-Key` (GUID `D`). Exige `medioPago == "caja"`, 1..100 líneas, 1..20 uds/línea, <=140 chars, líneas distintas por `(productoId, observacion)`. `201` nuevo, `200` reintento, `409 carta_cambiada`, `409 conflicto_idempotencia`, `422 solicitud_invalida`, `401`, `503 central_no_disponible`. | `PedidoServiceApi` |
| `GET /api/v1/public/pedidos/{id}` | `PedidoEndpoints.cs` | Header `Authorization: Bearer <token>`. `200` pedido propio (con `estado`, `estadoPago`, `motivoRechazo`, `lineas`), `404` si ajeno/inexistente, `401` si sesión vencida/cerrada/revocada. | `PedidoServiceApi` |
| `GET /api/v1/public/pedidos?pagina=1&limite=50` | `PedidoEndpoints.cs` | Header `Authorization: Bearer <token>`. `200` arreglo recientes primero (límite 1..100, `[]` válido), `400 paginacion_invalida`, `401`. | `PedidoServiceApi` |
| CORS `CartaWeb` | `Program.cs` | Permite `Web:Origenes` (en Development `http://localhost:5080`), métodos `GET, POST`, headers `Content-Type, Authorization, Idempotency-Key`, expone `Location`. | Compatible con `Modo = Api` |
| Bandeja POS (`GET/POST /api/v1/pos/pedidos`) | `PosPedidosEndpoints.cs` | Caja consulta y decide aceptar/rechazar (`motivo`); aceptar deja `EstadoPago = "PendienteEnCaja"`. | Consumido indirectamente vía seguimiento web |

---

## 2. Matriz de validación (Sección 04)

> Se distingue explícitamente entre **verificado en pruebas HTTP contra contrato fiel + Chromium** y **pendiente de entorno real con MySQL/POS/HTTPS**.

| # | Escenario | Entorno | Esperado | Observado / Evidencia | Estado |
|---|---|---|---|---|---|
| 1 | QR y sucursales (dos Mesas 01 en distintas sedes, QR revocado, inválido, mesa no habilitada, reutilización de sesión) | Unit/HTTP (`EntregaTresApiTests`) + Chromium (`01-mesa-validada-api`, `02-carta-api-agotado`) | Sede, salón, carta y precios propios; `410`/`403`/`400` correctos; refrescar carta no crea sesión | Verificado en 4 tests de `EntregaTresApiTests` + Chromium 0 errores | **Verificado (HTTP simulado + Chromium)** |
| 2 | Cuatro comensales aislados en la misma mesa (A hace 2da ronda) | Unit/HTTP (`EntregaTresApiTests`) | Misma `sesionMesaId`, 4 `sesionComensalId` y 4 Bearer; A ve 2 pedidos, B/C/D ven 1 | Verificado en `CuatroComensalesEnMismaMesa_CompartenAtencionYAislanSusPedidos` | **Verificado (HTTP simulado)** |
| 3 | Privacidad (B consulta ID de A -> 404; `GET /pedidos` excluye a A; nueva atención sin historial; QR nunca es Bearer) | Unit/HTTP (`EntregaTresApiTests`) | 404 sin detalles, `[]` válido, 401 en atención cerrada, 0 llamadas sin Bearer | Verificado en 2 tests de privacidad | **Verificado (HTTP simulado)** |
| 4 | Conexión, reintentos, idempotencia, 503, 409 conflicto, doble toque, almacenamiento bloqueado y cierre de pestaña | Unit/HTTP (`EntregaTresApiTests` + `RevisionPr32Tests`) | 503 + reintento = 1 alta (`200`), 409 detiene reenvío, doble toque = 1 alta, `localStorage` sin Bearer/QR | Verificado en 5 tests de `EntregaTresApiTests` + suite PR #32 | **Verificado (HTTP simulado)** |
| 5 | Carta modificada (`409 carta_cambiada`, revalidación, nueva clave, total del servidor, reglas 1..20/140 chars, otra sede intacta) | Unit/HTTP (`EntregaTresApiTests`) | Cambios mostrados, nueva `Idempotency-Key`, total del servidor, líneas idénticas combinadas | Verificado en 2 tests de `EntregaTresApiTests` | **Verificado (HTTP simulado)** |
| 6 | Caja (aceptar no marca pagado, rechazar con motivo y copiar sin reenviar, `Cancelado`/`Finalizado`, polling 10 s sin solapamiento) | Unit/HTTP (`EntregaTresApiTests`) + Chromium (`04-pedido-detalle-aceptado-api`, `05-mis-pedidos-api`) | Aceptado != Pagado, motivo visible, estados terminales detienen polling | Verificado en 2 tests + Chromium | **Verificado (HTTP simulado + Chromium)** |
| 7 | Regresión (móvil `390x844`, escritorio `1280x800`, modo `Simulado` y modo `Api`) | `dotnet test` (372/372) + 10 capturas Chromium | 0 regresiones en los 223 tests previos + 16 nuevos | 372/372 verde, 10 PNGs < 260 KB | **Verificado** |
| 8 | Prueba end-to-end contra API real + MySQL + caja POS real + celular en HTTPS | Entorno integrado (MySQL + API + POS + HTTPS) | Flujo completo real en BD MySQL y escaneo desde celular físico | No hay servidor MySQL, POS Windows ni HTTPS en este contenedor Linux | **Pendiente (desbloquea Alexander / entorno de pruebas)** |

---

## 3. Discrepancias y hallazgos documentados
1. **`POST /mesa/validar` no devuelve `salonId`:** `ContextoMesa.SalonId` queda en `Guid.Empty` en `Modo = Api` (aunque `MesaId` y `SucursalId` sí identifican de forma única a la mesa).
2. **`POST /mesa/sesion` devuelve `403 mesa_no_habilitada` tanto si falta atención abierta como si el QR fue revocado o no existe:** la web mitiga esto llamando primero a `POST /mesa/validar`, pero si se revoca el QR entre ambas llamadas el código `403` es ambiguo.
3. **`POST /pedidos` acepta únicamente `medioPago == "caja"`:** está alineado con el alcance actual sin pasarela, pero requerirá ampliación explícita en el backend si se habilitan otros medios en fases futuras.
4. **Cierre de sesión de pestaña pierde el Bearer (`TokenComensal`):** por seguridad `TokenComensal` no se persiste en `localStorage`; si el cliente cierra completamente el navegador tras enviar un pedido, una nueva llamada a `POST /mesa/sesion` genera otro `SesionComensalId` y no recupera el historial de la sesión anterior (debe verificar con caja).
5. **CORS en producción / pruebas desde celular:** `Program.cs` solo habilita `http://localhost:5080` por defecto en Development; probar desde un celular en LAN/HTTPS requiere configurar `Web:Origenes` en la API y servir ambos por HTTPS.


---

## 4. Primera revisión del PR #39 — Separación explícita de pruebas y requerimientos del backend

### 4.1 Clasificación de pruebas (Simuladas vs. API real vs. Pendientes por dependencia externa)

| Categoría | Qué cubre hoy | Evidencia / Estado |
|---|---|---|
| **A. Pruebas con servicios/HTTP simulados** | 250 pruebas en `SisRestaurant.Web.Tests` (`EntregaTresApiTests` + `RevisionPr39Tests` + suites Entregas 1 y 2) + recorrido real en Chromium (`Modo = Api` contra contrato HTTP fiel en `localhost:5205` con CORS). Cubre invalidación anticipada por 401/403/410, 4 motivos diferenciados, no reutilización de tokens rechazados, paginación >50 pedidos (125 pedidos en 3 páginas), coalescing, corte en página 2, estados `Desconocido` y log sanitizado. | **Verificado (383/383 verde + 10 capturas Chromium, 0 errores de consola)** |
| **B. Pruebas con API real** | `SisRestaurant.Api.Tests` (24/24 pruebas de la solución en CI/Docker). La web aún no se ha conectado contra una instancia viva de `SisRestaurant.Api` + MySQL en este contenedor porque no existe servidor MySQL local. | **24/24 tests API en verde; integración web→API viva pendiente de entorno** |
| **C. Pruebas pendientes por dependencia externa (entorno de @krialex123)** | Escaneo QR desde celular físico en HTTPS, carta/precios reales por sucursal en MySQL, registro real en MySQL, bandeja POS de caja (aceptar/rechazar), 4 celulares físicos en misma mesa, múltiples rondas, aislamiento entre sucursales, cambio de disponibilidad/precios en vivo, cortes de red reales y cierre/apertura de atención en MySQL. | **Pendiente por dependencia externa (entorno HTTPS + MySQL + POS + QR de prueba)** |

### 4.2 Requerimientos adicionales del backend (Sección 6)

1. **Endpoint de totales consolidados del comensal (`GET /api/v1/public/pedidos/resumen`)**
   - **Funcionalidad:** devolver totales consolidados (`pendientePago`, `pagado`, `cantidadPedidos`, `cantidadRechazados`, `moneda`) calculados en MySQL para la sesión vigente del comensal.
   - **Motivo:** evita recorrer múltiples páginas en el celular solo para mostrar la cuenta acumulada y elimina cualquier riesgo de totales inconsistentes durante cargas paginadas largas.
   - **Ejemplo:** `GET /api/v1/public/pedidos/resumen` con `Authorization: Bearer <token>` → `200 OK { "moneda": "PEN", "cantidadPedidos": 62, "pendientePago": 145.50, "pagado": 320.00, "rechazados": 2 }`.
   - **Prioridad:** Media-Alta.
   - **¿Bloquea Fase 2?:** No (la web ya pagina todas las páginas y oculta totales si hay interrupción).
   - **Alternativa temporal:** paginación completa con `GET /api/v1/public/pedidos?pagina=N&limite=50` + estado `Incompleto` ante cortes (ya implementado).

2. **`salonId` en `POST /api/v1/public/mesa/validar`**
   - **Funcionalidad:** incluir `salonId` (GUID) en la respuesta JSON de `POST /api/v1/public/mesa/validar`.
   - **Motivo:** distinguir salones por identificador estable aunque se renombren.
   - **Ejemplo:** `200 OK { "token": "...", "sucursalId": "...", "sede": "Sede Centro", "salonId": "...", "salon": "Salón Principal", "mesaId": "...", "numero": 1, "venceUtc": "..." }`.
   - **Prioridad:** Media. **¿Bloquea Fase 2?:** No. **Alternativa temporal:** `MesaId` + `SucursalId` (ya garantiza unicidad).

3. **Códigos diferenciados en `401/403/410` en endpoints públicos de sesión y pedidos**
   - **Funcionalidad:** devolver JSON `{ "codigo": "sesion_vencida" | "atencion_cerrada" | "qr_revocado" | "mesa_no_habilitada" }` en `/mesa/sesion`, `/pedidos` y `/pedidos/{id}`.
   - **Motivo:** mostrar al cliente la causa exacta sin ambigüedad.
   - **Ejemplo:** `401 { "codigo": "atencion_cerrada" }`, `410 { "codigo": "qr_revocado" }`, `403 { "codigo": "mesa_no_habilitada" }`.
   - **Prioridad:** Media-Alta. **¿Bloquea Fase 2?:** No. **Alternativa temporal:** `ErrorSesionApi` ya soporta tanto códigos explícitos como respaldo por código HTTP.

4. **Entorno de pruebas integrado (HTTPS + MySQL + CORS + QR de prueba + caja)**
   - **Funcionalidad:** URL HTTPS pública/túnel con API + MySQL poblado (2 sedes, salones, mesas, productos), CORS configurado en `Web:Origenes`, QR válidos/revocados y mecanismo POS para aceptar/rechazar pedidos.
   - **Motivo:** ejecutar la validación integral del punto 4 con celulares físicos.
   - **Prioridad:** Alta (para validación de campo). **¿Bloquea Fase 2?:** Solo las pruebas de entorno real (identificadas como pendientes por dependencia externa). **Alternativa temporal:** pruebas automatizadas HTTP fieles + Chromium local.


---

## 5. Segunda revisión del PR #39 — Endurecimiento de reintentos, parsing y ciclo de vida

- **Separación de consulta vs. reenvío:** `EnvioPedidoState.ReintentarAsync` exige coincidencia exacta de mesa, atención y comensal en reintentos manuales y automáticos; `PedidoServiceApi.EnviarAsync` valida `solicitud.SesionMesaId/SesionComensalId` contra `contexto` antes del `POST`; `MisPedidos.razor` nunca ejecuta `POST` desde avisos de otra atención y nunca expone referencias de otro comensal en dispositivo compartido.
- **Respuestas 200/201 no interpretables:** cuerpo vacío, JSON malformado o pedido sin ID válido se tratan como `RespuestaPedidoInciertaException` (estado `Verificando`, misma `Idempotency-Key`, carrito intacto).
- **Integridad de listados:** `GET /pedidos` distingue `[]` válido de `null`/vacío/no-arreglo/corrupto o elementos `null`/sin ID en cualquier página (`EstadoConsulta.Incompleto`, sin totales parciales).
- **Coalescing seguro:** `_listadosEnCurso` registra `TaskCompletionSource` antes de iniciar, usa `CancellationToken.None` interno con `.WaitAsync(ct)` independiente por solicitante y limpia antes de resolver en éxito, error o cancelación.
- **Suite completa verificada:** **398 / 398** (`SisRestaurant.Web.Tests`: 265/265, `SisRestaurant.Api.Tests`: 24/24, `PosCafeteria.Tests`: 109/109).

---

## 6. Tercera revisión del PR #39 — Privacidad en dispositivos compartidos y consulta individual

- **Avisos de sesiones anteriores:** si no se puede verificar que un envío pendiente pertenece al comensal actual, la web muestra solo un aviso genérico, sin sede, salón, mesa, hora ni referencias. Ocultar ese aviso no borra ningún pendiente. La consulta de solo lectura por referencia de envío sigue siendo una dependencia de backend; mientras no exista, la verificación es con caja sin usar la referencia.
- **Consulta individual:** `GET /api/v1/public/pedidos/{id}` debe devolver el pedido solicitado con su `id`. Si responde 200 con cuerpo vacío, JSON malformado, `null`, `id` ausente, vacío o distinto, la web no muestra otro pedido ni cambia estado o pago: informa «No pudimos actualizar tu pedido. Vuelve a consultar en un momento.» y marca el último estado válido como pendiente de actualización.
- **Verificación en caja:** caja todavía no permite buscar por los 8 caracteres de la referencia de envío; la web no promete esa búsqueda.

---

## 7. Observación posterior a la 3.ª revisión del PR #39 — Cambio rápido entre pedidos

- El detalle de pedido consulta cada pedido con `GET /api/v1/public/pedidos/{id}`. Al pasar de un pedido a otro, solo la consulta del pedido vigente puede actualizar la pantalla; una respuesta tardía del pedido anterior (finalizada, con error o inválida) se descarta. No cambia ningún contrato con la API.
