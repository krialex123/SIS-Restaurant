# Contratos propuestos y partes simuladas (revisión del PR #32)

> **Estado:** propuesta de la web para acordar con Alexander (backend/BD) y César (POS). Ningún endpoint de esta página existe todavía; la web los simula en el navegador (`Services/Simulado/`). Los nombres de campos y códigos pueden cambiar al acordarlos: la web los aísla detrás de los puertos `IMesaService`, `ICatalogoService` e `IPedidoService`.

## 1. Mesa, atención y comensal

| Concepto | Identificador | Vida | Quién lo emite (propuesta) |
|---|---|---|---|
| Mesa (identidad permanente) | `SucursalId + SalonId + MesaId` (+ `NumeroMesa` para mostrar) | Permanente | BD (tabla de mesas) |
| Atención / sesión de mesa | `SesionMesaId` | Desde que se abre la mesa hasta que caja la cierra | API, al primer escaneo si no hay una abierta |
| Comensal | `SesionComensalId` | Un celular dentro de una atención | API, firmado; el navegador solo lo guarda |

```
POST /api/v1/public/mesa/validar
{ "token": "…", "sesionMesaId": "… (opcional, la que el celular ya tenía)", "sesionComensalId": "… (opcional)" }

200 → { "sucursalId", "sede", "salonId", "salon", "mesaId", "mesaNumero",
        "sesionMesaId", "sesionComensalId", "venceUtc", "tokenComensal": "(firmado por la API)" }
401 QR revocado · 410 atención cerrada o sesión vencida · 404 QR no válido
```

Reglas:
- Una sola atención abierta por mesa. Si el celular manda una `sesionMesaId` que sigue abierta, la API devuelve el **mismo** comensal; si la atención se cerró, abre o usa la vigente y emite un comensal nuevo (no se hereda nada).
- Toda operación posterior (`POST /pedidos`, `GET /pedidos`, `GET /pedidos/{id}`) se autoriza con `tokenComensal`: la API comprueba que la atención sea la vigente de esa mesa y que el comensal pertenezca a ella. Respuestas: `401` QR revocado, `410` atención cerrada o vencida, `403` comensal de otra atención.
- La simulación confía en `venceUtc` del contexto y en los identificadores que manda el navegador; **no puede detectar un identificador falsificado**. Por eso en el piloto real el comensal debe ir firmado por la API.

Simulado en: `MesaServiceSimulado` (`ValidarAsync`, `VerificarSesionAsync`, `CerrarAtencionAsync`, `RevocarQrAsync`, `RestablecerQrAsync`), estado en `sessionStorage` (`sisweb.demo.sesiones-mesa`).

## 2. Pedidos (cambios respecto a la entrega 2)

```
POST /api/v1/public/pedidos
Authorization: Bearer {tokenComensal}
Idempotency-Key: {guid por confirmación}
{ "sesionMesaId", "sesionComensalId", "versionCarta", "medioPago": "caja", "comentario",
  "lineas": [ { "productoId", "cantidad", "observacion" } ] }      ← sin precios

GET /api/v1/public/pedidos?sesionMesaId=…   → solo los pedidos del comensal autenticado en esa atención
GET /api/v1/public/pedidos/{id}             → 404 si no es del comensal (no revelar que existe)
```

- **Misma `Idempotency-Key` + mismo contenido + mismo comensal** → devuelve el pedido ya registrado (200, `repetido: true`). Misma clave desde **otro** comensal o atención → `403` sin datos del pedido. Misma clave con otro contenido → `409`.
- La respuesta agrega los datos del cobro: `modalidadCobro` (`Individual | Agrupado | MesaCompleta | Online`), `cobroNumero`, `pagadoUtc`.
- Un bloqueo de producto **no modifica** pedidos aceptados: el pedido guarda nombre y precio histórico por línea.

Lado web: la clave se guarda por contexto (`sisweb.envio-pendiente:{sede}:{salón}:{mesa}:{atención}:{comensal}`, índice `sisweb.envios-pendientes`), se relee antes de enviar (si no se puede, no se envía) y se borra solo después de guardar el pedido registrado.

## 3. Disponibilidad y bloqueos por sede

```
POST   /api/v1/pos/sucursales/{sucursalId}/productos/{productoId}/bloqueos
{ "modalidad": "Temporal | HastaFinDelDia | HastaHabilitacionManual | OcultoEnCarta",
  "minutos": 30 (solo Temporal), "motivoInterno": "falta insumo" }
DELETE /api/v1/pos/sucursales/{sucursalId}/productos/{productoId}/bloqueos   → habilitar

GET /api/v1/public/carta?sucursalId=…                 → la carta ya aplica los bloqueos vigentes
GET /api/v1/public/disponibilidad?sucursalId=…&desde={version}
    → { "version": 42, "cambios": [ { "productoId", "disponible", "publicado" } ] }
```

| Modalidad | En la carta del cliente | Cuándo vuelve |
|---|---|---|
| Temporal | AGOTADO, no se puede agregar | Al cumplirse los minutos |
| HastaFinDelDia | AGOTADO | Al cierre del día operativo (propuesta: 04:00 hora de Lima) |
| HastaHabilitacionManual | AGOTADO | Cuando caja/cocina lo habilita |
| OcultoEnCarta | No aparece | Cuando se habilita |

- `motivoInterno` **nunca** sale en los endpoints públicos; la web muestra siempre: *«Este plato ya no está disponible. Lo sentimos, [nombre] se ha agotado por hoy. Puedes retirarlo de tu pedido o elegir otro plato de nuestra carta.»*
- Notificación: la web consulta `/disponibilidad` cada 20 s solo con la pestaña visible (`MonitorDisponibilidad`). Si el backend ofrece SignalR o SSE, se cambia la implementación de `INotificadorDisponibilidad` sin tocar las pantallas.
- Pendiente de acordar: si un bloqueo sube `VersionCarta` o solo cambia `disponible`/`publicado` (la web soporta ambos) y el horario exacto del cierre del día operativo por sede.

Simulado en: `BloqueosProductoDemo` (historial de eventos en `sisweb.demo.bloqueos`), aplicado por `CatalogoServiceSimulado`; se maneja desde `/demo`.

## 4. Cobros y modalidades de pago

```
POST /api/v1/pos/cobros
Idempotency-Key: {guid}
{ "sucursalId", "mesaId", "sesionMesaId", "modalidad": "Individual | Agrupado | MesaCompleta",
  "pedidoIds": [ … ] (Individual/Agrupado), "sesionComensalId": "… (Individual)" }

201 → { "cobroNumero", "total", "pedidoIds", "modalidad", "registradoUtc" }
409 YaCobrado (algún pedido ya está pagado) · 422 PedidoNoCobrable (rechazado u otra atención)
422 SinPedidosPendientes · 422 ModalidadNoHabilitada (Online)
```

| Modalidad | Qué cobra | Estado en la web |
|---|---|---|
| Individual | Los pedidos pendientes de un comensal | *Pagado individualmente en caja* |
| Agrupado | Los pedidos elegidos (de uno o varios comensales de la atención) | *Pagado en una cuenta agrupada* |
| MesaCompleta | Todo lo pendiente de la atención | *Pagado con la cuenta de la mesa completa* |
| Online | — | Deshabilitado (pasarela futura) |

Reglas: un pedido se cobra una sola vez (la BD debería tener un único cobro por pedido); repetir la misma solicitud devuelve el mismo cobro; un pedido rechazado no se cobra; después de pagar se pueden registrar nuevas rondas, que quedan pendientes; *Entregado · pago pendiente en caja* es un estado válido. El estado del pedido y el del pago siguen separados.

Simulado en: `PedidoServiceSimulado.RegistrarCobroAsync` (lista de cobros en `sessionStorage`), manejado desde `/demo`. El pago ya no avanza solo con el tiempo.

## 5. Dependencias

| Necesita | Con quién |
|---|---|
| Endpoints de mesa, pedidos, disponibilidad y cobros; firma del comensal | Alexander (backend) |
| Tablas: atención de mesa, comensal, pedido + detalle con precio histórico, historial de estados, clave de idempotencia, bloqueos por sede, cobro + detalle de cobro | Alexander (BD) |
| Cerrar atención, bloquear/habilitar platos, registrar cobros, aceptar/rechazar pedidos | César (POS) |
