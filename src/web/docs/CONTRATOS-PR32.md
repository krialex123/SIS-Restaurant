# Contratos reales, auditoría contra `main` (PR #36, #37 y #38) y matriz de validación — Fase 2 · Entrega 3

> **Estado (19/12/2026 · Entrega 3):** rama `feature/fase-02-web-entrega-3` creada desde `origin/main` (`74b7b6c`). Se conectaron los 3 adaptadores HTTP reales (`MesaServiceApi`, `CatalogoServiceApi`, `PedidoServiceApi`) en `src/web/Services/Api/` sin modificar ningún archivo fuera de `src/web/**` y `tests/SisRestaurant.Web.Tests/**`.

---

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
