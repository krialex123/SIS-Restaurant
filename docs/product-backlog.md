# Product Backlog — borrador para discusión

No es un compromiso de desarrollo. Los PBIs se refinan con historias de usuario, criterios ATDD, dependencias, responsables, prioridad y esfuerzo antes de pasar a Ready. Numeración preliminar; no equivale al número de Issue. Ningún sprint o responsable está asignado.

| PBI | Módulo | Resultado esperado | Estado |
|---|---|---|---|
| PBI-01 | MOD-01 | Adaptar identidad y flujo base, sin regresiones | Propuesto |
| PBI-02 | MOD-03 | Administrar salones | Propuesto |
| PBI-03 | MOD-03 | Administrar mesas y disponibilidad | Propuesto |
| PBI-04 | MOD-03 | Identificar mesas mediante QR seguro | Propuesto |
| PBI-05 | MOD-04 | Adaptar catálogo compartido y disponibilidad | Propuesto |
| PBI-06 | MOD-09 | Consultar carta desde celular | Propuesto |
| PBI-07 | MOD-10 | Carrito, cantidades y observaciones | Propuesto |
| PBI-08 | MOD-05 | Registrar pedido único y consultar estados | Propuesto |
| PBI-09 | MOD-07 | Recibir pedidos pagados y pendientes en caja | Propuesto |
| PBI-10 | MOD-07 | Buscar pedidos por mesa y número | Propuesto |
| PBI-11 | MOD-11 | Pagar online mediante proveedor evaluado | Por investigar |
| PBI-12 | MOD-07 | Cobrar pedido pendiente en caja sin duplicar | Propuesto |
| PBI-13 | MOD-11 | Verificar pagos, reintentos y conciliación | Propuesto |
| PBI-14 | MOD-08 | Integrar pedidos, ventas y stock | Propuesto |
| PBI-15 | MOD-12 | Emitir y consultar comprobantes electrónicos | Por validar |
| PBI-16 | MOD-13 | Reportar pedidos, ventas y medios de pago | Propuesto |
| PBI-17 | MOD-14 | Auditar operaciones y prevenir accesos indebidos | Propuesto |
| PBI-18 | MOD-02 | Adecuar roles y permisos | Propuesto |
| PBI-19 | MOD-16 | Conservar clientes e integrar datos pertinentes | Propuesto |
| PBI-20 | MOD-17 | Respaldar y recuperar datos consistentes | Propuesto |
| PBI-21 | MOD-05/MOD-06 | Evaluar comandas y gestión de cocina | Por decidir |
| PBI-22 | Transversal | Definir comunicación, consistencia y conectividad POS/web | Por investigar |

MOD-15: segunda etapa, fuera del backlog de implementación inicial.

## Ejemplos de criterios de aceptación por refinar

- PBI-08/09: dado un pedido QR confirmado, cuando se registra con pago pendiente o pagado, entonces caja puede localizarlo por número o mesa y consultar su estado.
- PBI-12: dado un pedido ya pagado, cuando se intenta cobrar de nuevo, entonces el sistema rechaza el cobro duplicado.
- PBI-13: dada una confirmación de pago repetida, cuando se procesa, entonces no se duplica la venta ni el pago.
- PBI-14: dado un cambio posterior de precio, cuando se consulta una venta anterior, entonces conserva el importe histórico.

## Flujo propuesto
Backlog → Ready → In progress → In review → Testing → Done. Bloqueos registrados en el Issue. La transición a Ready requiere alcance y aceptación acordados; Done requiere [Definition of Done](definition-of-done.md).
