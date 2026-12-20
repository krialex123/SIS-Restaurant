# SisRestaurant.Web — Aplicación web (Fase 2 · Entrega 3: de la carta al pedido real)

Blazor WebAssembly (`net10.0`) para que el cliente escanee el QR de su mesa, consulte la carta vigente de **su sede**, arme el carrito, confirme su pedido con idempotencia y haga seguimiento en «Mis pedidos» desde el celular o la PC.

## Modos de ejecución (`wwwroot/appsettings.json`)

| Modo | Configuración | Qué usa | Cuándo usarlo |
|---|---|---|---|
| **API real (`Api`)** | `"Modo": "Api"`, `"ApiBaseUrl": "http://localhost:5205"` | `MesaServiceApi`, `CatalogoServiceApi`, `PedidoServiceApi` contra `/api/v1/public/*` | Integración real con `SisRestaurant.Api` y MySQL (PR #36, #37 y #38 en `main`). Si el servidor no responde, informa el error sin inventar pedidos, estados ni cobros. |
| **Simulado (`Simulado`, por defecto)** | `"Modo": "Simulado"` | `MesaServiceSimulado`, `CatalogoServiceSimulado`, `PedidoServiceSimulado` | Pruebas locales sin MySQL ni API; claramente identificado como `DEMO` en la interfaz. |

### Inicio local (API + Web)
1. Levantar la API en `http://localhost:5205` (con MySQL, `Pedidos:Habilitados=true` y CORS permitiendo `http://localhost:5080`):
   ```bash
   dotnet run --project src/api/SisRestaurant.Api.csproj --urls http://localhost:5205
   ```
2. Configurar `src/web/wwwroot/appsettings.json` con `"Modo": "Api"` y `"ApiBaseUrl": "http://localhost:5205"`, y levantar la web en `http://localhost:5080`:
   ```bash
   dotnet run --project src/web/SisRestaurant.Web.csproj --urls http://localhost:5080
   ```
3. Entrar con `http://localhost:5080/mesa/<token-qr-64-hex>` (en modo `Simulado`, usar `/mesa/demo-m01` o la pantalla de inicio).

### Endpoints públicos consumidos en `Modo = Api`
- `POST /api/v1/public/mesa/validar` — valida el QR y muestra sede, salón y número (`400/404 qr_invalido`, `410 qr_revocado`).
- `POST /api/v1/public/mesa/sesion` — abre/reutiliza la sesión de comensal y obtiene el Bearer (`TokenComensal`, distinto del QR; `403 mesa_no_habilitada` pide consultar al personal).
- `POST /api/v1/public/carta/mesa` — carta propia de la sede del QR con `version` (`long`), moneda, categorías, productos y disponibilidad (sustituye `GET /carta` de demo; no crea sesiones).
- `POST /api/v1/public/pedidos` — `Authorization: Bearer <token de comensal>` + `Idempotency-Key` (GUID formato `D`, persistida antes de enviar). Combina líneas idénticas, valida 1..100 líneas, 1..20 unidades/línea, <=140 caracteres y `medioPago = "caja"`. Maneja `201`, `200` (reintento idempotente), `409 carta_cambiada`, `409 conflicto_idempotencia`, `400/422`, `401/403/410` y `503`/red.
- `GET /api/v1/public/pedidos/{id}` — detalle propio con seguimiento cada 10 s sin solicitudes solapadas; se detiene al salir (`IAsyncDisposable`) o en estado terminal (`Rechazado`, `Cancelado`, `Finalizado`, `Entregado + Pagado`). Aceptado y pagado se muestran siempre por separado.
- `GET /api/v1/public/pedidos?pagina=N&limite=50` — paginación completa hasta la última página (tope de seguridad 100 páginas), deduplicación por `id`, coalescing de llamadas concurrentes y control de cortes (`EstadoConsulta.Incompleto` sin mostrar totales parciales como definitivos); arreglo vacío `[]` es válido.
- **Sesiones invalidadas y estados desconocidos (1ra revisión PR #39):** cualquier `401/403/410` invalida de inmediato la sesión local (`MesaServiceApi`, `MesaState` y `sessionStorage`), impide reutilizar tokens rechazados, detiene el polling y diferencia `Vencida`, `AtencionCerrada`, `QrRevocado` y `MesaNoHabilitada`. Los estados no reconocidos o vacíos se mapean a `EstadoPedido.Desconocido` / `EstadoPago.Desconocido`, se excluyen de totales y se registran con `ILogger` sin credenciales ni datos sensibles.

> Ver auditoría completa de contratos, matriz de validación, evidencias y hallazgos en `src/web/docs/CONTRATOS-PR32.md` y `src/web/AVANCE.md`.

---

## Referencia anterior (Entregas 1 y 2)

Blazor WebAssembly (net10.0) para que el cliente entre por el QR de su mesa, vea la carta de **su sede** desde el celular o la PC y arme el carrito.
Desde la entrega 2 el carrito pasa por una **revisión final**, se **envía** con clave de reintento y se **sigue** en «Mis pedidos». El servidor de pedidos es **simulado dentro del navegador**: no se crea ningún pedido, venta ni pago real y nada llega al POS. Cocina queda para la entrega 4 (opcional).

> **Estado actual respecto a `main` (PR #34 y #35 ya mergeados)**
>
> | Capacidad | Qué ya ofrece la API en `main` | Qué sigue simulado en `src/web` | Qué queda pendiente |
> |---|---|---|---|
> | Validación de QR de mesa | `POST /api/v1/public/mesa/validar` (PR #34, MySQL) | `MesaServiceSimulado` en `sessionStorage` | Conectar `src/web` al endpoint real y alinear campos (`docs/CONTRATOS-PR32.md`) |
> | Carta por mesa / sede | `POST /api/v1/public/carta/mesa` (PR #34) y `GET /api/v1/public/carta` | `CartaServiceSimulado` (`wwwroot/demo`) por defecto | Consumir `POST /api/v1/public/carta/mesa` desde la web |
> | Sesión de mesa | `POST /api/v1/public/mesa/sesion` (PR #35, `SesionMesaId`) | `MesaServiceSimulado` (incluye `SesionComensalId`) | Acordar `SesionComensalId` y cierre de sesión desde caja/POS |
> | Registro y consulta de pedido | `POST /api/v1/public/pedidos` y `GET /api/v1/public/pedidos/{id}` (PR #35, con `Idempotency-Key`) | `PedidoServiceSimulado` en `sessionStorage` | Adaptador HTTP real de pedidos y alineación de campos/estados |
> | Listado propio (`Mis pedidos`) | No expuesto todavía | `PedidoServiceSimulado.ListarPropiosAsync` | Definir y exponer `GET /api/v1/public/pedidos` filtrado por atención/comensal |
> | Bloqueos por sede y día operativo | No expuesto todavía | `BloqueosProductoDemo` con hora de corte configurable por sucursal | Endpoint/persistencia en backend |
> | Cobros en caja y paso a POS | No expuesto todavía | `PedidoServiceSimulado.RegistrarCobroAsync` (pago en línea deshabilitado) | Integración POS y pasarela en etapas posteriores |
>
> **Limitación conocida en modo simulado al cerrar la pestaña:** el servidor simulado vive en `sessionStorage` (no se guardan pedidos, tokens ni credenciales en `localStorage`). Si se cierra la pestaña durante un envío incierto, el navegador borra `sessionStorage` y el registro simulado se pierde; si al reabrir la pestaña el servidor mantiene la identidad vigente (misma mesa, atención y comensal), la web muestra el aviso con la mesa y la hora `HH:mm` (sin la referencia de envío, porque caja todavía no permite buscar por ella) y bloquea el reenvío hasta que el comensal confirme; si no se puede verificar esa identidad exacta (como al borrarse el servidor simulado en `sessionStorage`), no atribuye el envío solo por coincidir la mesa ni bloquea a otro comensal en un dispositivo compartido. Con la API real sobre MySQL (`main`), el pedido y la sesión permanecen persistidos en el servidor.
>
> La interfaz lo indica siempre: banner superior, etiqueta **DEMO** junto a la mesa y aviso en la pantalla de acceso.

## Requisitos
- .NET SDK 10 (el repo lo fija en `global.json`).
- VS Code con la extensión **C# Dev Kit** (opcional, solo comodidad).

## Comandos (terminal de VS Code, desde la raíz del repo)

```bash
# Compilar toda la solución (debe dar 0 advertencias)
dotnet build POS-CAFETERIA-G.slnx -c Release

# Ejecutar la web con recarga en caliente
dotnet watch --project src/web/SisRestaurant.Web.csproj --urls http://0.0.0.0:5080

# Pruebas de la web
dotnet test tests/SisRestaurant.Web.Tests/SisRestaurant.Web.Tests.csproj -c Release
```

Abrir en el navegador: <http://localhost:5080/mesa/demo-m05> (o <http://localhost:5080/> para elegir un QR de prueba).

> En Windows, si `dotnet watch` no abre el navegador, copia la URL a Chrome o Edge. En Linux, la presentación WPF compila con `-p:EnableWindowsTargeting=true`.

## Rutas

| Ruta | Qué muestra |
|---|---|
| `/` | Pide escanear el QR. En simulación lista los QR de prueba por sede y los casos de error |
| `/mesa/{token}` | Valida el QR y muestra **sede, salón y mesa** antes de entrar a la carta. Sin registro del comensal |
| `/carta` | Carta de la sede: búsqueda por nombre, filtro por categoría, imagen o ilustración de respaldo, descripción, precio en S/ |
| `/producto/{id}` | Detalle, cantidad y observación para cocina (máx. 140 caracteres). Un plato no publicado en la sede no se encuentra |
| `/carrito` | Cantidades, quitar, comentario general (140), subtotal en S/, medio de pago DEMO y **Revisar pedido** |
| `/revision` | Revisión final: sede, salón y mesa, detalle, total, pago en caja; precios anterior/nuevo, agotados; **Confirmar y enviar** |
| `/pedidos` | Mis pedidos **de esta atención** (número, hora, importe, estado y pago), cuenta pendiente/pagada, aviso si hay un envío por verificar y, aparte, envíos pendientes de otra mesa o atención |
| `/pedido/{id}` | Número, hora, importe validado, estado del pedido y del pago por separado; seguimiento cada 10 s; rechazo con motivo; volver a pedir |
| `/confirmacion` | Se conserva por compatibilidad: redirige a `/pedidos` |
| `/demo` | **Simulador del local** (solo pruebas, enlace en el banner DEMO): otro comensal, cerrar atención y abrir otra, revocar/reactivar el QR, vencer la sesión, bloquear/habilitar platos y registrar cobros como caja |

En pantallas ≥ 1024 px el carrito aparece como panel lateral; en celular, como barra inferior.
El carrito y la mesa se conservan al recargar (`sessionStorage`).

## Acceso por QR (simulado)

| Token de prueba | Resultado |
|---|---|
| `demo-m01` … `demo-m05` | Sede Centro · Salón principal · mesas 1 a 5 (los de la Fase 1 siguen sirviendo) |
| `norte-m02`, `norte-m05` | Sede Norte · Terraza · mesas 2 y 5 (otra «mesa 5», con otros precios) |
| `demo-terraza-m05` | Sede Centro · Terraza · mesa 5 (misma sede y mismo número que `demo-m05`, otro salón) |
| `demo-vence-pronto` | Sede Centro · mesa 4 con sesión de 1 minuto, para ver el vencimiento |
| `demo-revocado` | «Este QR ya no está activo» |
| `demo-vencido` | «Tu sesión de mesa venció» |
| `demo-sin-conexion` | «No pudimos validar la mesa» (con **Reintentar**) |
| `demo-envio-incierto` | Sede Centro · mesa 6: el pedido se registra pero la respuesta «se pierde» → «Estamos verificando tu pedido» y reintento sin duplicar |
| `demo-caja-rechaza` | Sede Centro · mesa 7: caja rechaza el pedido tras un paso, con motivo, y se ofrece editar una copia |
| `demo-cambia-precio` | Sede Centro · mesa 8: al enviar sube S/ 2.00 el primer plato y se agota el último (si hay dos o más) |
| cualquier otro | «Código QR no válido» |

Reglas:
- **Sede, salón y mesa** se muestran al entrar, en la cabecera de la carta y en el encabezado (`Sede Centro · Mesa 05`).
- **QR inválido, revocado, vencido o sin conexión:** se borra la mesa de la sesión, por lo que **no se puede enviar** (ni confirmar la demo). La pantalla explica el motivo y ofrece **Volver a escanear**.
- **Sesión vencida con la carta abierta:** la carta se puede seguir mirando, pero aparece el aviso y el botón de confirmar queda deshabilitado. Se vuelve a comprobar al hacer clic.
- **Mesa, atención y comensal separados:** la mesa se identifica por sede + salón + mesa (`ContextoMesa.ClaveMesa`), la atención por `SesionMesaId` (`ContextoMesa.Clave`) y cada persona por `SesionComensalId` (`ContextoMesa.ClaveComensal`). El carrito queda asociado a la atención **y** al comensal: al cambiar de local, salón, mesa, atención o comensal se empieza un carrito nuevo y se avisa. Volver a escanear la **misma** mesa mientras la atención sigue abierta conserva el comensal y el carrito; si la atención se cerró, se empieza de cero.
- No se pide registro, nombre ni teléfono al comensal.

## Carta

- **Búsqueda por nombre**, sin distinguir mayúsculas ni tildes (`aji` encuentra «Ají de gallina»). Se combina con el filtro de categoría.
- Solo se muestran categorías con platos publicados.
- **No publicado** (`publicado: false`, ProductoSucursal.Publicado): no aparece en la carta, la búsqueda ni el detalle; si ya estaba en el carrito, queda como no disponible y bloquea la confirmación.
- **Agotado** (publicado y `disponible: false`): se muestra con la etiqueta AGOTADO y no se puede agregar.
- `publicado` es **opcional** en el JSON: la API de demostración no lo envía y se asume `true` (se espera que la vista CartaPublicada ya filtre).
- Imagen: si `imagenUrl` no viene o no carga, se ve la ilustración de respaldo.
- Datos demo: `carta-demo.json` (Sede Centro, chaufa S/ 22, Pachamanca no publicada) y `carta-demo-norte.json` (Sede Norte, chaufa S/ 25, Lomo saltado agotado, Picarones no publicados).

## Adaptadores reales y simulados

```
Services/
  ICatalogoService.cs, IMesaService.cs     puertos que usan las pantallas
  Api/CatalogoServiceApi.cs                REAL: GET /api/v1/public/carta (reutilizado de la Fase 1)
  Simulado/CatalogoServiceSimulado.cs      SIMULADO: wwwroot/demo/*.json por sede
  Simulado/MesaServiceSimulado.cs          SIMULADO: tokens de prueba (sustituye a POST /mesa/validar)
  Simulado/SedesDemo.cs                    sedes ficticias Centro y Norte
  AdaptadoresWeb.cs                        elige los adaptadores según appsettings y publica EstadoIntegracion
```

No hay `MesaServiceApi`: se agregará cuando se acuerde el contrato de `POST /mesa/validar`. Las pantallas no cambian, porque dependen de `IMesaService` y `ContextoMesa`.

## Reglas del carrito

- **Máximo 20 unidades por línea** (producto + observación). Una misma línea no puede superar `CarritoState.CantidadMaxima`.
- Si una acción dejaría una línea por encima de 20, **se rechaza completa**: el carrito no cambia (no se recorta a 20) y se muestra el aviso **«Máximo 20 unidades por producto»**, no el mensaje de éxito.
  - **Carta (botón +):** aviso rojo emergente; el carrito queda igual.
  - **Detalle del producto:** aviso dentro de la página (junto a la cantidad) y aviso emergente; la persona se queda en el detalle para bajar la cantidad.
  - **Carrito:** el botón **+** se deshabilita al llegar a 20 y la línea muestra «Máximo 20 unidades por producto».
- Resultados en código: `ResultadoAgregar.CantidadMaximaSuperada` (al agregar) y `ResultadoCambio.CantidadMaximaSuperada` (al cambiar la cantidad de una línea). Cantidad menor que 1 al agregar → `CantidadInvalida`; al cambiar la cantidad, menor que 1 quita la línea.
- Datos de `sessionStorage` alterados a mano con cantidades fuera de rango se normalizan al cargar (1 a 20); no es una acción de la persona usuaria.
- El texto del aviso está en `CarritoState.MensajeCantidadMaxima` para que todas las pantallas digan lo mismo.

## Cuándo se puede confirmar el pedido DEMO

`ReglasConfirmacion.Evaluar` decide si el botón **Confirmar pedido DEMO** está habilitado, y se vuelve a evaluar al hacer clic. Se bloquea, en este orden, si:

| Motivo (`MotivoBloqueo`) | Qué ve la persona |
|---|---|
| `SinMesa` / `SesionVencida` | «No se puede enviar ningún pedido hasta validar la mesa» + Volver a escanear |
| `CarritoVacio` | Carrito vacío |
| `CarritoPendienteDeValidar` | Carrito anterior sin mesa: **Usar en esta mesa** o **Empezar uno nuevo** |
| `SinConexion` | No se pudo revisar la carta; el carrito se conserva + **Reintentar** |
| `CartaSinRevalidar` | «Revisando la carta y los precios…» (consulta en curso) |
| `RestauranteNoDisponible` | La carta trae `restauranteDisponible: false`; el carrito se conserva |
| `ProductosNoDisponibles` | Quitar los agotados o no publicados |
| `MedioPagoNoHabilitado` | Elegir un medio disponible |

- La carta de la sede se consulta con `RevalidacionCartaState` (carta, detalle, panel lateral y `/carrito` comparten el resultado). Cada consulta exitosa resincroniza el carrito; si falla, el carrito no cambia.
- **Pago en línea:** deshabilitado mientras `MediosPago.PasarelaOnlineHabilitada` sea `false` (no hay pasarela). Se muestra como «Próximamente», no se puede elegir y un valor `"online"` guardado en la sesión no se restaura.
- **Carrito anterior sin mesa** (p. ej. de la Fase 1): con productos se conserva pero no se asocia a la mesa nueva hasta que la persona lo valide; vacío se asocia directamente. Ver `CarritoState.PendienteDeValidar`, `UsarCarritoEnMesa` y `EmpezarCarritoNuevo`.

## Pedidos (entrega 2, simulado)

Flujo: **Carrito → Revisar pedido → Revisión final → Confirmar y enviar → Mi pedido**.

- **Antes de enviar** se aplican las reglas de la entrega 1 (mesa y sesión vigentes, carrito validado para la mesa, restaurante disponible, sin agotados, pago en caja) y, además, se **revalida la carta sin caché**. Si algo falla, el carrito se conserva y no se envía nada.
- **Cambio de precio:** la revalidación ya no actualiza el precio en silencio. Cada línea recuerda el precio que la persona vio (`ItemCarrito.PrecioAnterior`); la revisión muestra *anterior → nuevo* y pide **Acepto los precios nuevos** antes de confirmar (`MotivoBloqueo.CambiosDePrecioSinConfirmar`). Si el servidor responde que la carta cambió (versión, precio o agotado), no registra nada: la web revalida, marca los cambios y pide confirmar de nuevo sin borrar el resto.
- **Clave de reintento (Idempotency-Key):** se genera y se guarda en `sessionStorage` **antes** de enviar. Si no llega respuesta (sin red, tiempo agotado), aparece **«Estamos verificando tu pedido»**, se conserva el carrito y **Reintentar** manda la misma clave con el mismo contenido; el servidor devuelve el pedido ya registrado en lugar de crear otro. Al recargar la revisión se reintenta solo. Mientras haya un envío por verificar no se puede iniciar otro (`MotivoBloqueo.EnvioEnVerificacion`). Si el carrito se editó mientras tanto, no se borra al resolverse.
- **Mis pedidos y seguimiento:** número, hora, importe validado por el servidor, estado del pedido (Enviado, Aceptado, En preparación, Listo, Entregado, Rechazado) y del pago (pendiente en caja, registrado) por separado, con texto además de color. Consulta cada 10 s con la pantalla visible y se detiene al terminar (rechazado, o entregado y cobrado) o al salir. Solo se ven pedidos de la misma mesa, sesión de mesa y comensal.
- **Rechazo:** se explica el motivo y se ofrece **Editar una copia del carrito**. **Volver a pedir** crea un carrito nuevo con la ronda anterior. Ninguno de los dos envía nada: se revisan precios y disponibilidad y se omiten (avisando) los agotados o las líneas que superarían 20 unidades, sin recortar.
- **Se mantiene:** máximo 20 unidades por línea sin recortar, observación y comentario de 140 caracteres, pago en línea deshabilitado (el servidor simulado también lo rechaza), carrito antiguo de otra mesa sin adoptar en silencio, `CartaDto.Version` long.
- Contrato propuesto (`Models/PedidoDtos.cs`): `POST /api/v1/public/pedidos` con cabecera `Idempotency-Key` y cuerpo `{ sesionMesaId, sesionComensalId, versionCarta, medioPago, comentario, lineas: [{ productoId, cantidad, observacion }] }` (sin precios); respuesta con `id, numero, sucursalId, sede, mesaNumero, registradoUtc, moneda, total, medioPago, estado, estadoPago, motivoRechazo, comentario, lineas`. `GET /api/v1/public/pedidos/{id}` con la misma autorización de sesión. **Pendiente de acordar con Alexander**; ver `AVANCE.md`.

## Revisión del PR #32 (sesiones, recuperación, disponibilidad y pagos)

Detalle de contratos y de lo simulado: [`docs/CONTRATOS-PR32.md`](docs/CONTRATOS-PR32.md).

**Mesa, atención y comensal**
- Identidad permanente: `SucursalId + SalonId + MesaId` (y número de mesa). Atención temporal: `SesionMesaId`, una sola abierta por mesa y compartida por todos los comensales. Comensal: `SesionComensalId`, uno por celular.
- Cada comensal tiene su carrito y su historial; **solo ve sus pedidos** de la atención actual (`ListarPropiosAsync` y `ObtenerAsync` validan sede, mesa, atención y comensal). Se pueden hacer varios pedidos y rondas.
- **Nueva atención** (caja cierra la anterior): no hereda carrito, historial ni envíos pendientes. Mismo número de mesa en otro salón u otra sede = otra mesa.
- El servidor simulado valida la vigencia de la sesión **antes** de devolver pedidos por `Idempotency-Key`, en `ConsultarAsync` y en `ListarPropiosAsync`. Si venció, se cerró o el QR fue revocado, rechaza sin exponer datos y la interfaz pide **Volver a escanear el QR** (`EstadoSesionMesa`, `MensajesQr.Sesion`).

**Recuperación y duplicados**
- El envío pendiente se guarda con una clave por contexto (`sisweb.envio-pendiente:{sede}:{salón}:{mesa}:{atención}:{comensal}`). Solo se reintenta solo el de la atención y el comensal actuales; los de otra mesa o atención se muestran aparte en Mis pedidos y solo se verifican a pedido, sin crear otro pedido.
- `sessionStorage` se usa con `AlmacenSeguro`: un error de lectura o escritura (modo privado, cuota llena, bloqueado) no rompe la app y se avisa con un banner. Si la clave de reintento **no se puede guardar y releer**, **no se envía** (`SinRespaldo`) y el carrito se conserva.
- Se reutiliza la misma `Idempotency-Key` para un resultado incierto. El pendiente se borra **solo** después de guardar (y comprobar) el pedido registrado. Recuperar un pedido por clave exige la misma sesión de mesa y comensal (si no, `NoAutorizado`, sin datos).
- Doble clic: el bloqueo se toma antes de cualquier espera y el botón se deshabilita.
- **Recarga vs. cierre del navegador:** al recargar (`sessionStorage`) se conserva el carrito y el pendiente para reintento automático; al cerrar y reabrir el navegador (`sessionStorage` se borra), `IAlmacenLocal` (`localStorage`) conserva solo referencias mínimas con vencimiento (sin platos, precios, observaciones ni datos personales) para recuperar el comensal y sus pedidos desde el servidor y avisar si quedó un envío incierto sin duplicarlo.

**Disponibilidad**
- Bloqueos por sede: **temporal** (minutos), **hasta fin del día operativo** (configurable por sucursal en `appsettings.json` y en `/demo`, soporta cierres antes y después de medianoche), **hasta habilitación manual** (permanece bloqueado tras el cierre del día) y **oculto en la carta**. Agotado = etiqueta AGOTADO y sin botón de agregar; oculto = no aparece.
- `MonitorDisponibilidad` actualiza la carta **sin recargar**: aviso inmediato del simulador y consulta ligera cada `IntervaloDisponibilidadSegundos` (20 s) solo con la pestaña visible; se libera con `IAsyncDisposable`. Listo para cambiarlo por SignalR/SSE.
- Si un plato del carrito se agota: mensaje amable (*«Este plato ya no está disponible. Lo sentimos, [nombre] se ha agotado por hoy…»*), **nunca** el motivo interno, botón para retirar solo ese plato (o todos los no disponibles), total recalculado y hasta 3 alternativas de la misma categoría con precio parecido.
- Se revalida antes de confirmar. Un bloqueo **no cambia** pedidos ya aceptados.

**Pagos** (`ModalidadPago`)
- **Individual** (cada comensal paga lo suyo), **Agrupado** (una persona paga pedidos elegidos), **Mesa completa** (todo lo pendiente de la atención) y **Online** (deshabilitado).
- El pago ya **no avanza solo con el tiempo**: lo registra caja (simulada en `/demo`). Mis pedidos y el detalle muestran *Entregado · pago pendiente en caja*, *Pagado individualmente*, *Pagado en una cuenta agrupada* o *Pagado con la cuenta de la mesa completa*, con el número de cobro.
- Un pedido ya cobrado no se vuelve a cobrar (`YaCobrado`); repetir la misma solicitud devuelve el mismo cobro. Después de pagar se pueden hacer nuevas rondas, que quedan pendientes.

**Detalle visual:** en el cambio de precio ya no queda un «c/u» suelto: la línea dice *Precio por unidad: S/ 16.50 → S/ 18.50* y no se corta.

## Configuración (`wwwroot/appsettings.json`)

| Clave | Valor | Efecto |
|---|---|---|
| `Modo` | `Simulado` (por defecto) | Lee la carta de `wwwroot/demo/` según la sede |
| `Modo` | `Api` | Llama a `GET {ApiBaseUrl}/api/v1/public/carta` (la API debe permitir CORS desde la web). La validación del QR **sigue simulada** |
| `ApiBaseUrl` | `http://localhost:5205` | URL de la API |
| `LatenciaSimuladaMs` | `600` | Retardo artificial para ver el esqueleto de carga (poner `0` para quitarlo) |
| `SesionSimuladaMinutos` | `120` | Duración de la sesión de mesa simulada |
| `PasoEstadoSimuladoSegundos` | `15` | Cada cuánto avanza el estado simulado del pedido (Enviado → Aceptado → En preparación → Listo → Entregado). El pago lo registra caja en `/demo` |
| `IntervaloDisponibilidadSegundos` | `20` | Cada cuánto se consulta la disponibilidad con la pestaña visible (además del aviso inmediato del simulador) |
| `DiaOperativo` | `ZonaHorariaHoras: -5`, `CierrePorDefecto: 04:00`, `CierrePorSucursal` | Horario de cierre del día operativo por sucursal (ej. Sede Centro `04:00`, Sede Norte `02:00`); editable en `/demo` |

## Color del POS
Los colores están en variables CSS (`wwwroot/css/tokens.css`). Para probar el rojo del POS sin tocar código, abre cualquier ruta con `?tema=pos` (por ejemplo `/mesa/demo-m05?tema=pos`).

## Probar desde el celular (misma red Wi-Fi)
1. Ejecuta con `--urls http://0.0.0.0:5080`.
2. Permite el puerto 5080 en el firewall de Windows (red privada).
3. En el celular abre `http://IP-DE-TU-PC:5080/mesa/demo-m05`.

## Pruebas

```bash
dotnet test tests/SisRestaurant.Web.Tests/SisRestaurant.Web.Tests.csproj -c Release
```

292 pruebas xUnit:
- **Observación posterior a la 3.ª revisión del PR #39** (`RevisionPr39CuartaTests`, 8 casos): cambio rápido entre pedidos en el detalle, ejercitando el coordinador real `SeguimientoPedidoDetalle` que usa `PedidoDetalle.razor`. Se demora la consulta de A con `TaskCompletionSource`, se abre B y luego se libera A como `Finalizado`/`Cancelado`, con sesión inválida, con `RespuestaInvalida`, con excepción o cancelada: B se consulta de inmediato, conserva sus datos y avisos, y su seguimiento sigue actualizándose; solo hay consultas (0 envíos); al salir de la pantalla la consulta pendiente se cancela y una respuesta tardía se descarta.
- **Tercera revisión del PR #39** (`RevisionPr39TerceraTests`, 17 casos): dispositivo compartido con dos personas en mesas distintas y en dos atenciones sucesivas de la misma mesa (B solo ve un aviso genérico sin sede, salón, mesa, hora ni referencias; ocultarlo no borra el pendiente de A; B puede hacer su propio pedido; consultar u ocultar genera 0 `POST`; A, al volver a su sesión, conserva y verifica su envío); vistas sin datos de envíos de otras atenciones ni referencias de 8 caracteres; `GET /pedidos/{id}` con HTTP 200 vacío, JSON malformado, `null`, ID ausente, vacío o distinto del solicitado → `EstadoConsulta.RespuestaInvalida` con «No pudimos actualizar tu pedido. Vuelve a consultar en un momento.», en consulta manual y seguimiento automático, recuperándose con la respuesta válida siguiente y sin `POST`; `401`/`403`/`410` y `404` siguen diferenciados; mensaje de verificación en caja igual al sugerido.
- **Segunda revisión del PR #39** (`RevisionPr39SegundaTests`, 17 casos): bloqueo de reintentos manuales y automáticos al cambiar mesa/atención/comensal tanto en `EnvioPedidoState` como en `PedidoServiceApi.EnviarAsync` y `PedidoServiceSimulado.EnviarAsync` (0 `POST`), separación de consulta/verificación en `MisPedidos.razor` con verificación en caja y aislamiento en dispositivo compartido; respuesta HTTP 200/201 vacía, JSON malformado o pedido sin ID válido tratada como resultado incierto (`RespuestaPedidoInciertaException`, conserva carrito, cuerpo e `Idempotency-Key`, muestra «Estamos verificando tu pedido» y recupera con una sola alta); distinción en `ListarPropiosAsync` entre `[]` válido y respuestas/registros corruptos (`ListadoPedidosIncompletoException` en primera o última página, sin totales definitivos); ciclo de vida seguro de `_listadosEnCurso` (respuesta síncrona inmediata, cancelación independiente entre dos solicitantes concurrentes y limpieza tras error o cancelación).
- **Primera revisión del PR #39** (`RevisionPr39Tests`, 12 casos): invalidación de sesión en 401/403 (limpieza de `sessionStorage` y `localStorage`, aviso «Tu sesión ya venció» sin restaurar sesión muerta), paginación completa con `Pagina`/`TamanioPagina` y estado incompleto ante corte, estados desconocidos sin perder registro y concurrencia/descarte de resultados obsoletos en `ListarPropiosAsync`.
- **Entrega 3 — Integración API real** (`EntregaTresApiTests`, 22 casos): adaptadores HTTP reales (`CatalogoServiceApi`, `MesaServiceApi`, `PedidoServiceApi`), contrato `POST /qr/resolver`, `GET /carta`, `POST /pedidos` con `Idempotency-Key`, `GET /pedidos/propios`, encabezados `X-Sesion-Mesa` / `X-Sesion-Comensal`, timeout, errores HTTP y recuperación en modo `Api`.
- **Segunda revisión del PR #32** (`RevisionPr32SegundaRevisionTests`, 20 casos): validación de sesión vigente antes de devolver por `Idempotency-Key` (vencida, cerrada, revocada), rechazo de consultas y listado con mensaje para reescanear, aislamiento de nueva atención, recuperación legítima abierta vs. cerrada, recarga (`sessionStorage`) vs. cierre/reapertura de navegador (`localStorage` mínimo sin datos sensibles, sin duplicados y sin heredar tras cerrar atención), y cierre del día operativo configurable por sucursal (distintos horarios, cruce de medianoche, rehabilitación automática vs. bloqueo manual, lectura desde configuración).
- **Revisión del PR #32** (`RevisionPr32Tests`, 38 pruebas): los 25 escenarios pedidos (`Escenario01` a `Escenario25`: cuatro comensales, varias rondas, nueva atención, igual número en otro salón y otra sede, cambio de mesa con envío pendiente, sesión vencida y QR revocado, corte antes y después de registrar, recarga, fallo de `sessionStorage`, reintentos y doble clic, pedidos de otro comensal, rechazo, agotado y oculto sin recargar, cambio de precio, recuperación de disponibilidad, diferencia entre sedes, retirar solo los afectados, pago pendiente, individual, agrupado, nueva ronda tras pagar y segundo cobro rechazado) y apoyo: bloqueo sin efecto en pedidos aceptados, motivo interno nunca visible, monitor que libera recursos, fin del día operativo a las 04:00 de Lima, carrito vacío para otro comensal, volver a escanear, claves estables y pago en línea deshabilitado.
- **Entrega 2** (`EntregaDosTests`, 38 pruebas): envío normal y total recalculado por el servidor; solicitud con sesiones, versión, pago en caja, comentario y sin precios; clave guardada antes de enviar; revalidación sin caché; envío incierto que conserva carrito y clave y cuyo reintento no duplica, también tras recargar; corte antes de llegar; no iniciar otro envío; carrito editado mientras se verifica; misma clave con otro contenido; bloqueos (sin conexión, restaurante no disponible, sesión vencida, contexto sin sesión de mesa, carrito antiguo); reglas del servidor sin recortar (21 unidades, 141 caracteres, pago en línea, QR revocado, otra sesión, agotado); cambio de precio y agotado con aceptación explícita, también tras recargar; estados por tiempo con pago separado; rechazo con motivo y copia sin envío; volver a pedir con agotados y 19 + 5; solo pedidos propios; consulta sin conexión; Mis pedidos tras recargar; comentario general.
- **QR y sesión** (`MesaTests`): sede, salón y mesa; mesa 5 en dos sedes; inválido, revocado, vencido y sin conexión; vencimiento con reloj simulado; contexto de la Fase 1 o corrupto descartado; textos de error.
- **Sede y carta** (`SedeCartaTests`, `CartaFiltroTests`): precio distinto por sede, agotado en una sede y disponible en otra, caché por sede, sede desconocida, no publicados ocultos, búsqueda sin tildes, categoría + búsqueda, agotado no se agrega.
- **Sesión del carrito** (`SesionCarritoTests`): cambiar de sede o de mesa vacía el carrito, la misma mesa lo conserva, persistencia al recargar, un carrito sin mesa no se adopta en silencio.
- **Adaptadores** (`AdaptadoresTests`): todo simulado por defecto; `Modo = Api` usa `CatalogoServiceApi` y la mesa sigue simulada.
- **Revisión del PR #31** (`RevisionPr31Tests`): `CartaDto.Version` long (valor mayor que `int`), restaurante no disponible, fallo de conexión que conserva el carrito, reintento que desbloquea y resincroniza precios, respuesta tardía ignorada, pago en línea deshabilitado y no restaurado, carrito anterior sin mesa pendiente de validar (usar, empezar nuevo, recarga, vaciado, otra mesa).
- **Carrito, catálogo y moneda** de la Fase 1, con los casos de cantidad máxima (rechazo sin cambiar la cantidad, 20 exactos permitidos, normalización al restaurar).

También se hizo un recorrido en navegador (Chrome headless, 390×844 y 1280×800) con un script fuera del repo; el script, sus resultados y las capturas van en la evidencia de la entrega (en la revisión del PR #32: 76 comprobaciones y 14 pantallas por medida).

## Estructura
```
Models/      DTOs del contrato real (CartaDto, ProductoDto…), ContextoMesa (supuesto) y modelos de la UI
Services/    Puertos, adaptadores Api/ y Simulado/ (carta, QR, pedidos), estado de mesa/carrito/filtro/envío, reglas
Components/  Piezas reutilizables (tarjeta, panel de carrito, aviso de QR, datos de la mesa…)
Pages/       Una página por ruta
wwwroot/     index.html, css (tokens, animaciones, app), demo/carta-demo*.json
docs/        CONTRATOS-PR32.md: contratos propuestos (sesiones, bloqueos, cobros) y partes simuladas
```
