# SIS-Restaurant — Diseño técnico inicial

**Versión:** 0.2 — arquitectura y frecuencia de sincronización acordadas con el Git Master; contratos y reglas operativas propuestos para revisión del equipo.
**Fase:** 01, días 2–3. **Rama de trabajo:** `feature/fase-01-backend`.
**Alcance:** modelo conceptual, sincronización, seguridad y contratos iniciales. No constituye una migración ni una especificación definitiva de producción.

## 1. Decisiones de arquitectura

- POS existente: C# / WPF / .NET 10, EF Core y SQLite. Conservar servicios, pruebas y ventas históricas.
- Backend: ASP.NET Core Web API, MySQL central, HTTPS. Validar proveedor MySQL/EF Core con una prueba de compatibilidad antes de instalar dependencias.
- Web responsive alojada en el servidor, accesible desde QR sin instalar aplicación. Los celulares no acceden directamente a MySQL. En la primera versión los pedidos móviles requieren conexión del cliente y del restaurante.
- SQLite conserva las operaciones locales del POS; un servicio de sincronización envía y recibe operaciones por API, nunca mediante copia directa de archivos o replicación indiscriminada de tablas.
- Primera versión: un POS operativo por establecimiento; contemplar identificadores de restaurante y dispositivo desde el modelo. No habilitar múltiples escritores offline hasta resolver conflictos de inventario y caja.
- Primera activación online, operación offline posterior con usuarios previamente autorizados. Instalación/actualización automatizada con respaldo, migración controlada y credenciales por dispositivo.
- Elegir frontend, alojamiento, proveedor de pagos/facturación e instalador mediante evaluaciones de Fase 1. No comprometer fechas comerciales hasta validar el flujo de desconexión.

## 2. Modelo conceptual inicial

El código base contiene `Producto`, `Categoria`, `Cliente`, `Usuario`, `Venta`, `DetalleVenta`, `Pago`, `Comprobante`, `Caja`, `CajaMovimiento`, `MovimientoStock` y `Negocio`. `Venta.NumeroMesa` ya existe, pero no hay entidad de mesa; `Venta` y `Pago` requieren personal autorizado en el flujo actual. El pago digital existente es de confirmación manual. El comprobante existente es interno, sin validez tributaria. No modificar estos comportamientos sin pruebas de regresión.

| Entidad propuesta | Campos principales (conceptuales) | Reglas |
|---|---|---|
| Restaurante | Id global, nombre, estado, configuración | Identidad central; evaluar vínculo con Negocio existente |
| Dispositivo | Id global, RestauranteId, estado, última conexión | Credenciales independientes, revocables |
| Salon | Id global, RestauranteId, nombre, activo | Nombre único según regla acordada |
| Mesa | Id global, SalonId, RestauranteId, número, capacidad, activo | Número único por salón; pertenencia consistente |
| MesaQr | Id global, MesaId, hash del token, activo | Token aleatorio revocable; no autoriza pedidos por sí solo |
| SesionMesa | Id global, MesaId, inicio, expiración, estado | Autorizar pedidos del consumo activo; mecanismo de apertura por acordar |
| Pedido | Id global, RestauranteId, MesaId, SesionMesaId opcional, número visible, origen, estado, estadoPago, moneda, total, fecha UTC, versión | Mesa obligatoria en QR; total validado; número visible no equivale a autorización |
| DetallePedido | Id global, PedidoId, ProductoId global, nombre histórico, cantidad, precio unitario histórico, observación | Cantidad positiva, importes con dos decimales, productos válidos |
| IntentoPago | Id global, PedidoId, proveedor, referencia, importe, moneda, estado, fecha | Referencia única según proveedor/cuenta; múltiples intentos, no múltiples cobros exitosos para un pedido |
| Venta (existente) | Identificador global y vínculo opcional a Pedido | Conservar IDs locales y ventas sin pedido; vínculo único para pedido finalizado en MVP |
| Pago (existente) | Vínculo a Venta, datos de cobro; referencia verificada si online | No confundir confirmación manual con verificación del proveedor |
| Producto (existente) | Identificador global, descripción, imagen, datos de catálogo | Conservar ID local, precio, stock y categoría; decidir mecanismo de imágenes |
| Outbox | OperacionId global, tipo, entidad, versión, payload, intentos, estado | Crear en la misma transacción que el cambio comercial |
| Inbox | RestauranteId, OperacionId, resultado, fecha | Restricción única y efecto de negocio transaccional |
| ControlSincronizacion | DispositivoId, cursor, última sincronización | Avanzar cursor después de aplicar cambios de forma durable |
| ConflictoSincronizacion | OperacionId, motivo, estado, resolución | No sobrescribir ventas ni inventario silenciosamente |

Los identificadores globales se generan como UUID. No reemplazar de golpe las claves enteras existentes: agregar correspondencias o columnas globales con restricciones únicas y migración controlada. Campos, cardinalidades y nombres aún sujetos a revisión. El número de pedido visible se asigna de forma que no colisione entre orígenes; UUID es la clave de integración. No incluir secretos en payloads.

```mermaid
erDiagram
    RESTAURANTE ||--o{ DISPOSITIVO : registra
    RESTAURANTE ||--o{ SALON : contiene
    RESTAURANTE ||--o{ PRODUCTO : administra
    SALON ||--o{ MESA : contiene
    MESA ||--o{ MESA_QR : identifica
    MESA ||--o{ SESION_MESA : habilita
    MESA o|--o{ PEDIDO : recibe
    SESION_MESA o|--o{ PEDIDO : autoriza
    RESTAURANTE ||--o{ PEDIDO : registra
    PEDIDO ||--|{ DETALLE_PEDIDO : contiene
    PRODUCTO ||--o{ DETALLE_PEDIDO : referencia
    PEDIDO ||--o{ INTENTO_PAGO : inicia
    PEDIDO o|--o| VENTA : origina
    VENTA ||--o| PAGO : registra
    VENTA ||--o| COMPROBANTE : genera
```

## 3. Estados y sincronización

- Pedido: pendiente de aceptación, aceptado, en atención, atendido, finalizado o rechazado/cancelado. No confundir con pago.
- Pago: pendiente, en proceso, pagado, incierto, reembolsado (si se aprueba devolución). Un intento puede resultar rechazado; ello no implica que el pedido entero esté cancelado. La transición a pagado requiere evidencia válida de cobro. No aceptar estados enviados por el navegador.
- Catálogo: POS administra y publica versiones. La nube muestra una copia; la disponibilidad final se confirma en el restaurante antes de iniciar un pago web. Definir reserva/expiración y descuento de stock en la siguiente revisión.
- Pedidos web: nube registra solicitud y entrega al POS; POS valida y guarda aceptación/rechazo de forma durable. La nube recibe la decisión. No ofrecer pago online ni confirmación definitiva de atención sin aceptación vigente.
- Ventas locales: el POS guarda venta, pago local, stock, caja y registro Outbox en una transacción. Si no hay internet se conserva pendiente. Al recuperar conexión se envía con OperacionId estable.
- Pagos online: la nube registra el resultado verificado por el proveedor y lo comunica al POS. Si se pierde conexión después de iniciar el pago, conservar estado incierto/en proceso y bloquear cobro alternativo de ese pedido hasta conciliación. El flujo para expirar y liberar la reserva debe acordarse; no liberar automáticamente un pago incierto. El POS finaliza una única venta asociada cuando se verifica pago y se cumplen reglas de caja/stock. No atribuir un pago digital a efectivo ni inventar usuario/turno.
- El receptor confirma un lote solo tras persistir los efectos e Inbox. Reintentos con espera creciente y mismo ID; duplicados devuelven resultado anterior. Rechazar payload diferente con ID ya utilizado. Los cambios entrantes se aplican con cursor y versión, sin marcar sincronizado antes del acuse. Conflictos se registran y se resuelven mediante reglas explícitas.
- UI: estados conectado, sin conexión, sincronizando, pendiente de revisión; distinguir último contacto, pendientes y errores. El estado conectado se comprueba contra la API y el canal de sincronización, no solo conexión Wi-Fi.

### 3.1. Frecuencia de sincronización acordada

| Parámetro | Valor inicial |
|---|---|
| Envío de nuevas operaciones | Inmediato tras confirmar la transacción local |
| Verificación de pendientes y recuperación de eventos | Cada 5 segundos con conexión |
| Comprobación de recuperación de conexión | Cada 10 segundos, durante desconexión |
| Reintentos transitorios por operación | 5, 10, 30, 60 segundos; después hasta 300 segundos, con variación aleatoria |
| Máximo por lote | 100 operaciones, sujeto a límite de bytes y pruebas |
| Notificaciones de pedidos | SignalR propuesto como aviso; recuperación durable por pull |
| Confirmación | Solo después de confirmar transacción del receptor |

Los intervalos son configurables; no constituyen una garantía de latencia. El servicio no transmite toda la BD en cada intervalo. Una sola ejecución de sincronización por dispositivo, sin solapar lotes; recuperar pendientes al iniciar Windows/POS y al recuperar conexión. Los fallos permanentes de validación o autorización no se reintentan indefinidamente: se registran y requieren revisión. Respetar Retry-After, límites de API y dependencias de operaciones. Nunca borrar datos comerciales por un error de sincronización.

### 3.2. Reglas propuestas para cerrar el diseño (requieren validación del equipo)

- QR fijo: identifica mesa mediante token aleatorio revocable. El personal habilita una sesión de consumo temporal; un código de sesión de corta duración entregado en el restaurante evita que una foto del QR baste para pedir desde fuera. Limitar intentos, caducidad y alcance. El QR puede abrir la carta sin sesión activa; crear pedidos exige sesión válida. No exponer códigos en logs.
- Disponibilidad: el servicio local mantiene contacto periódico autenticado. Como valor inicial, marcar no disponible para nuevas solicitudes tras 30 segundos sin contacto exitoso; incluso con contacto reciente, no confirmar el pedido sin acuse durable del POS. Caducidad y reconexión requieren pruebas de red.
- Existencias: proponer reserva local transaccional al aceptar el pedido; disponibilidad = stock físico menos reservas activas. Las ventas presenciales respetan reservas. Convertir reserva en salida definitiva una sola vez al finalizar venta. Liberar solo ante cancelación o vencimiento seguro; nunca liberar si el resultado de un pago es incierto. Política de duración y productos con observaciones diferentes por validar.
- Cobro: en esta primera versión, una venta final por pedido y pago completo; sin división de cuentas. Antes de iniciar pago online, POS debe registrar de forma durable un bloqueo de cobro para ese pedido y confirmar a nube; el POS desconectado respeta el bloqueo. Si se está procesando un cobro en caja, la nube no habilita pago online. Mantener bloqueo hasta resultado definitivo verificado y conciliado. No permitir que el navegador desbloquee o confirme un pago. Evaluar autorización previa de turno, cierre y atribución contable de pagos recibidos tras cierre; no asignarlos a una caja o usuario ficticios. Probar carrera entre pago web y caja.
- Identidad: cada restaurante y dispositivo tiene identificador global; conservar PK enteras heredadas, agregar identificadores globales con unicidad. Propietario del dato se deriva de identidad autenticada, nunca del payload. Guardar el identificador de idempotencia y una huella del contenido con el efecto del negocio; limitar reenvíos fuera de orden y registrar conflictos. No usar timestamps como único criterio de orden.
- Instalación: primera activación online; usuario introduce un código de activación de un solo uso. El instalador prepara directorio local, esquema y servicio de inicio automático; actualización con respaldo previo y prueba de recuperación. Sincronización y restauración requieren política de credenciales y permisos; una restauración antigua no autoriza reenviar cobros ni sobrescribir registros centrales. No incluir claves comunes en el instalador.
- Offline: personal previamente habilitado, con política de vigencia y permisos aprobada; las revocaciones no se conocen inmediatamente. Mantener venta presencial/efectivo. No iniciar nuevos pedidos móviles ni pagos web sin aceptación local; facturación electrónica sujeta a reglas de contingencia verificadas.

## 4. Contratos REST iniciales v1 (borrador)

Todos los importes en PEN con dos decimales. JSON con camelCase, UTC ISO 8601, identificadores globales UUID. Prefijo `/api/v1`. Los contratos son una referencia para prototipos con datos ficticios, no endpoints implementados.

| Método y ruta | Acceso | Resultado |
|---|---|---|
| GET /health | Técnico, sin datos internos | Estado de servicio mínimo |
| POST /api/v1/public/mesa/validar | Público, limitado | Contexto de mesa y sesión autorizada, si existe |
| GET /api/v1/public/carta | Contexto público de restaurante | Catálogo publicado, versión, disponibilidad estimada |
| POST /api/v1/public/pedidos | Sesión de mesa válida | Solicitud registrada, pendiente de aceptación |
| GET /api/v1/public/pedidos/{id} | Autorización específica de pedido | Estado de pedido y pago, sin datos ajenos |
| POST /api/v1/public/pedidos/{id}/pagos | Autorización específica de pedido | Inicio de pago solo si aceptación vigente y elegible |
| GET /api/v1/pos/salones | Personal/dispositivo autorizado | Salones de su restaurante |
| GET /api/v1/pos/mesas | Personal/dispositivo autorizado | Mesas de su restaurante |
| POST /api/v1/sync/heartbeat | Dispositivo autenticado | Estado de contacto y disponibilidad; no confirma pedidos |
| GET /api/v1/pos/pedidos | Personal/dispositivo autorizado | Pedidos de su restaurante |
| POST /api/v1/sync/push | Dispositivo autenticado | Acuse por operación, incl. duplicados/conflictos |
| GET /api/v1/sync/pull?cursor=... | Dispositivo autenticado | Eventos y próximo cursor |

### Ejemplo: carta publicada

```json
{
  "version": 12,
  "moneda": "PEN",
  "restauranteDisponible": true,
  "categorias": [{"id": "550e8400-e29b-41d4-a716-446655440010", "nombre": "Platos"}],
  "productos": [{
    "id": "550e8400-e29b-41d4-a716-446655440011",
    "categoriaId": "550e8400-e29b-41d4-a716-446655440010",
    "nombre": "Lomo saltado",
    "descripcion": "Plato de ejemplo",
    "imagenUrl": null,
    "precio": 25.00,
    "disponible": true
  }]
}
```

### Ejemplo: solicitud de pedido

Autorización de sesión de mesa en un encabezado seguro; el servidor deriva restaurante y mesa desde ella. `Idempotency-Key` estable para reintentos de la misma solicitud.

```json
{
  "versionCarta": 12,
  "lineas": [{
    "productoId": "550e8400-e29b-41d4-a716-446655440011",
    "cantidad": 2,
    "observacion": "Sin cebolla"
  }],
  "preferenciaPago": "caja"
}
```

Respuesta de ejemplo (202; recepción, no aceptación definitiva):

```json
{
  "pedidoId": "550e8400-e29b-41d4-a716-446655440012",
  "numeroPedido": "W-000001",
  "estadoPedido": "pendienteAceptacion",
  "estadoPago": "pendiente",
  "moneda": "PEN",
  "total": 50.00,
  "puedePagarOnline": false
}
```

El backend calcula el total y el restaurante valida precio/disponibilidad; si cambia el precio, solicitar reconfirmación explícita antes del cobro. No aceptar precio, descuento, restaurante, mesa ni estado de pago como datos confiables del navegador. La consulta posterior requiere un permiso específico de pedido; UUID o número visible por sí solos no autorizan acceso.

Errores previstos: 400 validación, 401 sin autenticación, 403 permiso insuficiente, 404 recurso inexistente/no visible, 409 conflicto de versión/operación, 429 límite de solicitudes, 503 restaurante no disponible para nuevas solicitudes. Incluir código funcional, mensaje seguro e identificador de correlación; no exponer trazas ni secretos.

### Ejemplo: intercambio de operaciones de sincronización (borrador)

El dispositivo se identifica por su credencial autenticada. Enviar eventos comerciales explícitos, no SQL ni tablas completas. Ejemplo de cambio de catálogo (datos ficticios):

```json
{
  "operaciones": [{
    "operacionId": "550e8400-e29b-41d4-a716-446655440020",
    "tipo": "catalogo.productoActualizado.v1",
    "entidadId": "550e8400-e29b-41d4-a716-446655440011",
    "version": 13,
    "fechaUtc": "2026-12-10T18:30:00Z",
    "datos": {"nombre": "Lomo saltado", "precio": 25.00, "activo": true}
  }]
}
```

Respuesta ilustrativa, tras persistencia durable:

```json
{
  "resultados": [{
    "operacionId": "550e8400-e29b-41d4-a716-446655440020",
    "estado": "aplicada"
  }]
}
```

Estados por operación: `aplicada`, `duplicada` (mismo contenido y efecto ya aplicado), `conflicto`, `rechazada`, `reintentar`. El dispositivo conserva pendientes hasta acuse válido; los conflictos y rechazos permanecen visibles. El pull entrega eventos ordenados por cursor opaco del servidor; persistir el cursor junto con la aplicación local de cambios. Versionar cada tipo de evento. El ejemplo de catálogo no es todavía un esquema completo ni sirve para transmitir ventas.

## 5. Seguridad e instalación

- HTTPS; MySQL no público; credenciales de servicio restringidas, fuera de repositorio; validar autenticación y autorización por objeto y restaurante en servidor.
- Sesiones temporales de mesa/pedido, QR revocable, límites de solicitudes, validación de entradas y tamaños. No guardar tokens en texto claro ni registrar valores sensibles en logs. No almacenar PAN completo/CVV; usar flujo del proveedor y confirmar firma/evento/importe/moneda/referencia en backend.
- Identidad de dispositivo por activación de un solo uso; credenciales protegidas por Windows, rotación/revocación. Usuarios offline previamente habilitados con vigencia acordada; las revocaciones no llegan mientras esté desconectado. Definir qué operaciones sensibles requieren conexión.
- SQLite: directorio con permisos restringidos, respaldos cifrados, evaluar cifrado en reposo según amenaza. Instalador con runtime, migración explícita, servicio automático y pruebas de arranque; actualizaciones preservan datos. No migrar una BD real sin respaldo verificable.
- Auditar cambios de catálogo, accesos, pagos, anulaciones y sincronización. Separar ambientes desarrollo/pruebas/producción. Evitar datos de clientes reales en el repositorio público.

## 6. Pruebas y siguientes pasos

1. Venta local sin internet: persiste junto con Outbox; reiniciar POS no pierde pendientes.
2. Repetición de envío o pérdida de respuesta: un solo efecto comercial; acuse recuperable.
3. Pedido web con restaurante desconectado: no se confirma ni se cobra.
4. Pago online incierto: no se habilita cobro en caja; al confirmar el proveedor, se refleja una sola operación.
5. Credencial/mesa/pedido de otro restaurante: acceso rechazado; no fuga de datos.
6. QR revocado o sesión vencida: no permite crear pedido.
7. Datos históricos de venta preservados tras cambios de catálogo y migraciones.
8. Instalación/actualización: preserva datos, servicio se inicia y sincroniza después de recuperación.

9. Carrera de cobros: si se inicia el bloqueo de pago web, caja no cobra incluso offline; si caja ya está cobrando, web no inicia otro cobro. Recuperar bloqueo solo por conciliación válida.
10. Restauración de respaldo y replay: no reaplicar operaciones confirmadas ni crear referencias duplicadas; reconciliar con estado central.
11. Fallo entre guardar venta y enviar: venta y Outbox sobreviven en la misma transacción; un fallo antes de commit no crea registros parciales.

**Siguiente entrega:** revisar con integrantes 2 y 3 los contratos de carta/mesa y las reglas propuestas de sesión, reserva, bloqueo de pago, cierre de caja y política offline. Crear API mínima de salud y lectura ficticia en rama propia. Validar MySQL/EF Core mediante prueba de concepto antes de migrar. Añadir pruebas específicas de API/web al CI cuando existan; el CI heredado no las cubre todavía. No se han ejecutado migraciones ni creado componentes en GitHub por este documento.
