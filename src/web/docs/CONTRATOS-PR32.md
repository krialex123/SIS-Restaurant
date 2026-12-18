# Contratos propuestos, auditoría contra `main` (PR #34 y #35) y partes simuladas

> **Estado (17/12/2026 · segunda revisión del PR #32):** se integró `origin/main` (`344effa`, que incluye los PR #34 y #35 del backend) en `feature/fase-02-web-entrega-2` sin conflictos y sin modificar `src/api`, `src/dominio`, `src/infraestructura`, `src/presentacion` ni `datos/`.
> La web mantiene una separación estricta entre **servicios simulados** (`Services/Simulado/`) y **adaptadores reales** (`Services/Api/`), controlados desde `AdaptadoresWeb.cs`.

---

## 1. Auditoría de compatibilidad: `main` (PR #34 y #35) vs. `src/web`

### 1.1 Qué ya existe en `main`
| Componente en `main` | Archivo | Qué hace hoy |
|---|---|---|
| `POST /api/v1/public/mesa/validar` | `src/api/Endpoints/MesaEndpoints.cs` | Valida token QR (64 hex, hash SHA-256), responde `{ token, sucursalId, sede, mesaId, salon, numero, venceUtc }`. `400/404 qr_invalido`, `410 qr_revocado`. |
| `POST /api/v1/public/carta/mesa` | `src/api/Endpoints/MesaEndpoints.cs` | Valida QR y lee la vista `CartaEfectiva` (aplica `ProductoBloqueo`). Devuelve `{ sucursalId, version, moneda, restauranteDisponible, categorias, productos }`. |
| `POST /api/v1/public/mesa/sesion` | `src/api/Endpoints/PedidoEndpoints.cs` | Requiere `SesionMesa` abierta (`CierreUtc IS NULL`). Inserta `SesionComensal` y devuelve `{ sesionMesaId, sesionComensalId, token, venceUtc }` (Bearer 64 hex). `403 mesa_no_habilitada` si no hay atención abierta. |
| `POST /api/v1/public/pedidos` | `src/api/Endpoints/PedidoEndpoints.cs` | Exige `Authorization: Bearer {token}` e `Idempotency-Key` (GUID formato `D`). Autoriza sesión vigente (bloqueando `SesionComensal` con `FOR UPDATE`), comprueba idempotencia por `(EmpresaId, SucursalId, SesionComensalId, Clave)`, valida `VersionCarta`, disponibilidad, 1..20, 140 chars y `MedioPago == "caja"`, recalcula precios en servidor y registra en `Pedido`, `PedidoDetalle`, `PedidoEstadoHistorial`, `SolicitudIdempotente` y `EventoSincronizacion`. |
| `GET /api/v1/public/pedidos/{id}` | `src/api/Endpoints/PedidoEndpoints.cs` | Exige `Bearer {token}` vigente (`401` si vencida/cerrada/revocada). Devuelve el pedido solo si pertenece al mismo `SesionComensalId` y `SesionMesaId` (`404` en caso contrario). |
| Esquema MySQL (`001_central.sql`, `002_pedidos.sql`) | `datos/mysql/` | Tablas `MesaQr`, `SesionMesa` (1 abierta por mesa), `SesionComensal`, `Pedido`, `PedidoDetalle`, `PedidoEstadoHistorial`, `SolicitudIdempotente`, `EventoSincronizacion`, `ProductoBloqueo` y vista `CartaEfectiva`. |

### 1.2 Diferencias detectadas (para coordinar antes de tocar contratos compartidos)

| Área | En `main` (PR #34 y #35) | En `src/web` (actual) | Impacto / Acción recomendada |
|---|---|---|---|
| **Flujo de acceso por QR** | Dos pasos: `POST /mesa/validar` (visualización, sin sesión) + `POST /mesa/sesion` (emite `sesionMesaId`, `sesionComensalId` y `token` Bearer). | Un paso en `IMesaService.ValidarAsync` devuelve `ContextoMesa` completo. | **Compatible por adaptador:** en Entrega 3, `MesaServiceApi` encadenará ambas llamadas y guardará el Bearer en memoria/almacenamiento sin cambiar las pantallas. |
| **Identificador `SalonId`** | `POST /mesa/validar` devuelve `salon` (nombre), pero **no devuelve `salonId`**. | `ContextoMesa` incluye `SalonId` (Guid) para distinguir salones por ID. | **Coordinar con Alexander:** agregar `salonId` a la respuesta de `POST /mesa/validar` (la tabla `Salon` ya está en el `JOIN`). |
| **Formato de token QR** | `TokenMesa.EsValido` exige 64 caracteres hexadecimales minúsculos (`[0-9a-f]{64}`). | Los tokens demo son legibles (`demo-m05`, etc.). | **Sin impacto en simulación:** en `Modo = Api` los QR reales usarán los tokens de 64 hex. |
| **Endpoint de carta por sede** | `POST /api/v1/public/carta/mesa` (recibe `{ token }`, usa `CartaEfectiva`). | `CatalogoServiceApi` sigue llamando a `GET /api/v1/public/carta` (endpoint demo de Fase 1). | **Pendiente para Entrega 3:** al integrar la API real, actualizar `CatalogoServiceApi` para usar `POST /api/v1/public/carta/mesa` con el token del QR. |
| **Estados del pedido (`EstadoPedido`)** | BD permite `pendienteAceptacion, aceptado, enPreparacion, listo, entregado, rechazado, cancelado, finalizado`. `Leer()` mapea `pendienteAceptacion -> Enviado` y capitaliza el resto. | `EstadoPedido` tiene `Enviado, Aceptado, EnPreparacion, Listo, Entregado, Rechazado` (faltan `Cancelado` y `Finalizado`). | **Incompatibilidad menor a coordinar:** agregar `Cancelado` y `Finalizado` al enum `EstadoPedido` de `src/web` en Entrega 3 (o confirmar si la API pública proyectará ambos). |
| **Campos de cobro en `PedidoDto`** | `main` devuelve `estadoPago` (`PendienteEnCaja | Pagado`) y `medioPago` (`caja | online`). No devuelve `modalidadCobro`, `cobroNumero` ni `pagadoUtc`. | En `PedidoDto` esos tres campos son opcionales (`null` por defecto). | **Compatible hoy:** la deserialización funciona tal cual. Coordinar su incorporación cuando exista la tabla de cobros. |
| **`Subtotal` en detalle** | `PedidoDetalle` devuelve `subtotal` calculado en BD. | `LineaPedidoDto` calcula `Subtotal => Cantidad * PrecioUnitario`. | **Compatible:** `System.Text.Json` ignora propiedades extra. |
| **`Idempotency-Key`** | `PedidoEndpoints.Registrar` exige `Guid` en formato `"D"` (36 chars con guiones). | `EnvioPedidoState` genera `Guid.NewGuid().ToString()` (formato `"D"`). | **100% compatible.** |
| **Error `carta_cambiada` (409)** | Devuelve `{ codigo: "carta_cambiada", versionCarta, cambios: [{ productoId, nombre, precioNuevo, disponible }] }`. | `ResultadoEnvioPedido` espera `Cambios: CambioProducto(ProductoId, Nombre, PrecioNuevo, Disponible)`. | **100% compatible.** |
| **Error `403 mesa_no_habilitada`** | `POST /mesa/sesion` devuelve `403` si caja no abrió `SesionMesa`. | La simulación abre automáticamente la atención al primer escaneo. | **Coordinar con Alexander y César:** definir si la mesa se abre desde el POS antes de escanear o al primer escaneo; en la web mostrar mensaje claro si `403 mesa_no_habilitada`. |
| **CORS en `src/api`** | `src/api/Program.cs` todavía no configura `AddCors` / `UseCors`. | Blazor WASM corre en otro origen/puerto en desarrollo. | **Coordinar con Alexander:** habilitar CORS para el origen de la web en Entrega 3. |

### 1.3 Endpoints y contratos que todavía faltan en `main`
1. **`GET /api/v1/public/pedidos`** (listado de pedidos propios del comensal autenticado en la atención vigente): necesario para «Mis pedidos» y para recuperar pedidos registrados tras cerrar y reabrir el navegador.
2. **Mecanismo de recuperación/vinculación de sesión tras cierre del navegador** (opcional: reanudar `SesionComensal` vigente o código corto de transferencia entre dispositivos/pestañas).
3. **`GET /api/v1/public/disponibilidad?desde={version}`** (o hub SignalR / SSE) para actualización reactiva de productos agotados/ocultos sin descargar toda la carta.
4. **Endpoints POS para `ProductoBloqueo`** (`POST`/`DELETE`) y **configuración de cierre del día operativo por sucursal** (ej. `Sucursal.HoraCierreOperativo` + `ZonaHoraria` en BD para calcular `FinUtc` al bloquear «hasta fin del día»).
5. **Endpoints POS para `SesionMesa`** (abrir/cerrar atención desde caja) y **cobros** (`POST /api/v1/pos/cobros` con modalidades `Individual | Agrupado | MesaCompleta`, tabla de cobros e idempotencia).

---

## 2. Reglas implementadas en la web (segunda revisión del PR #32)

### 2.1 Validación de sesiones y autorización de pedidos
- En `PedidoServiceSimulado.EnviarAsync`, la **vigencia de la sesión** (`VerificarSesionAsync`) se valida **antes** de consultar la clave de idempotencia (alineado con `PedidoEndpoints.Registrar` en `main`). Una sesión vencida, cerrada o con QR revocado recibe `EstadoEnvio.SesionInvalida` sin devolver datos ni crear duplicados.
- En `ConsultarAsync` y `ListarPropiosAsync`, también se valida la vigencia de la sesión antes de devolver pedidos; si venció, se cerró o el QR fue revocado, se lanza `SesionPedidoInvalidaException` (equivalente al `401` de `PedidoEndpoints.Consultar`) y la interfaz (`MisPedidos`, `PedidoDetalle`) muestra un mensaje claro para **volver a escanear el QR** sin exponer pedidos previos.
- **Recuperación de un pedido legítimo cuya respuesta se perdió antes del cierre de sesión:**
  - Mientras la sesión siga **abierta y vigente**, el reintento con la misma `Idempotency-Key` devuelve el pedido registrado sin duplicar.
  - Si la sesión se **cerró, venció o revocó** antes de completar el reintento, el servidor **no expone** el pedido ni crea otro: la web descarta el pendiente local, evita reintentarlo en una atención nueva e indica al cliente que escanee el QR o confirme en caja (donde el pedido ya figura en el historial de la atención anterior).

### 1.4 Resumen comparativo (API en `main` vs. simulación en `src/web` vs. pendiente)

| Capacidad | Ya existe en la API (`main`, PR #34 y #35) | Sigue simulado en `src/web` | Pendiente |
|---|---|---|---|
| Validación de QR | `POST /api/v1/public/mesa/validar` | `MesaServiceSimulado` (`sessionStorage`) | Adaptador HTTP real + alinear nombres de campos |
| Carta de mesa/sede | `POST /api/v1/public/carta/mesa` y `GET /api/v1/public/carta` | `CartaServiceSimulado` (`wwwroot/demo`) | Consumir `POST /api/v1/public/carta/mesa` |
| Sesión de atención | `POST /api/v1/public/mesa/sesion` | `MesaServiceSimulado` (con `SesionComensalId`) | Acordar `SesionComensalId` y cierre desde POS |
| Crear y consultar pedido | `POST /api/v1/public/pedidos`, `GET /api/v1/public/pedidos/{id}` | `PedidoServiceSimulado` (`sessionStorage`) | Adaptador HTTP real + verificación de persistencia |
| Listado de pedidos propios | — | `PedidoServiceSimulado.ListarPropiosAsync` | Endpoint `GET /api/v1/public/pedidos` por sesión |
| Bloqueos por sede / día operativo | — | `BloqueosProductoDemo` | Contrato y persistencia backend |
| Cobros en caja / POS | — | `PedidoServiceSimulado.RegistrarCobroAsync` | Integración POS (fuera de esta entrega) |

### 2.2 Recarga de página vs. cierre y reapertura de la pestaña
- **Recarga de página (F5):** `sessionStorage` se conserva intacto; se recuperan mesa, carrito, envío pendiente y reintento automático con la misma `Idempotency-Key`.
- **Cierre completo de pestaña (`page.close()`) y reapertura:** el navegador borra todo `sessionStorage`.
  - **Limitación honesta del modo simulado:** como `PedidoServiceSimulado` y `MesaServiceSimulado` guardan su estado en `sessionStorage` (para no colocar pedidos, sesiones ni credenciales en `localStorage`), cerrar la pestaña también borra el registro del servidor simulado. Con la API real sobre MySQL (`main`), el pedido sí permanece persistido en el servidor.
  - `IAlmacenLocal` (`localStorage`) guarda **únicamente** referencias mínimas con vencimiento (`VenceUtc`, purgadas al expirar): `sisweb.recuperacion.identidades` (`SesionMesaId`, `SesionComensalId`, `VenceUtc`) y `sisweb.recuperacion.envios` (`ClaveIdempotencia`, sede/salón/mesa, hora `CreadoUtc`, `ClaveMesa` y `VenceUtc`). **Nunca** se guardan credenciales, tokens de QR, platos, precios, observaciones ni datos personales en `localStorage`.
  - Al reabrir la pestaña y volver a escanear el QR, `AvisoTrasCierre` y el bloqueo de «Confirmar y enviar» solo se activan cuando la referencia vigente en `localStorage` corresponde exactamente a la misma **mesa, atención y comensal** (`ClaveComensal`). Si no se puede comprobar esa identidad (por ejemplo, al haberse borrado el servidor simulado en `sessionStorage`), no se atribuye el envío solo por coincidir la mesa para evitar mostrar avisos ajenos o bloquear a otro comensal en dispositivos compartidos. Al descartar (`DescartarAvisoTrasCierreAsync()`), solo se elimina la referencia del comensal actual.
  - Cuando caja cierra la atención (`CerrarAtencionAsync`), las referencias locales de esa mesa se limpian para que una **nueva atención** no herede avisos ni datos de la anterior.
- **Propuesta con backend real:** emitir un token de comensal de vida corta en cookie `HttpOnly; SameSite=Lax; Secure` (o almacenamiento local cifrado/opaco de un token revocable) + `GET /api/v1/public/pedidos` para reconstruir el estado 100% desde el servidor tras reabrir el navegador.

### 2.3 Cierre del día operativo configurable por sucursal
- Se eliminó el horario fijo `04:00` de la lógica de negocio (`BloqueosProductoDemo`).
- `ConfiguracionDiaOperativo` permite configurar `ZonaHoraria`, `CierrePorDefecto` y `CierrePorSucursal` (desde `wwwroot/appsettings.json` y editable en vivo en `/demo`), soportando tanto locales que cierran **después de medianoche** (ej. `02:00`, `04:00`) como **antes de medianoche** (ej. `23:30`).
- Los bloqueos `HastaFinDelDia` se rehabilitan automáticamente al pasar la hora de cierre de esa sucursal; los bloqueos `HastaHabilitacionManual` permanecen vigentes después del cierre hasta que personal autorizado los retire.

---

## 3. Qué sigue simulado y dependencias pendientes

| Parte | Estado actual | Dependencia para pasar a real |
|---|---|---|
| Validación QR y sesiones (`MesaServiceSimulado`) | Simulado (`sessionStorage` + `localStorage` mínimo) | Adaptador `MesaServiceApi` contra `POST /mesa/validar` y `POST /mesa/sesion` + `salonId` en respuesta + CORS (Alexander). |
| Carta por sede (`CatalogoServiceSimulado`) | Simulado por defecto (`Modo = Api` usa demo Fase 1) | Conectar `CatalogoServiceApi` a `POST /api/v1/public/carta/mesa` (Alexander). |
| Pedidos (`PedidoServiceSimulado`) | Simulado | Adaptador `PedidoServiceApi` contra `POST /pedidos` y `GET /pedidos/{id}`, más nuevo `GET /pedidos` y estados `Cancelado`/`Finalizado` (Alexander). |
| Bloqueos y día operativo (`BloqueosProductoDemo`) | Simulado (configurable en `appsettings.json` y `/demo`) | Endpoints POS sobre `ProductoBloqueo`, `GET /disponibilidad` (o SignalR/SSE) y horario operativo por sucursal en BD (Alexander + César). |
| Cobros y cierre de atención | Simulado en `/demo` | Endpoints POS de cobros y apertura/cierre de `SesionMesa` (Alexander + César). |
| Pago en línea | Deshabilitado | Pasarela de pagos (fase futura). |
