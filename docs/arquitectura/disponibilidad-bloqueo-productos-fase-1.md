# Disponibilidad y Bloqueo de Productos por Sucursal - Fase 1 (Observacion 5 - PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Alcance:** Propuesta visual y reglas de comportamiento sobre `CatalogoBocetoWindow` (sin cambios en backend, MySQL, migraciones ni `RUTA_DB`).
- **Coordinacion futura con backend:** permisos definitivos por rol, persistencia, historial de auditoria y sincronizacion entre sucursales.

## 1. Evaluacion de opciones solicitadas
- **Bloqueo temporal:** suspender la venta de un plato por un lapso acotado o mientras se repone insumo (p. ej. arroz chaufa de pollo).
- **Bloqueo hasta finalizar el dia operativo:** deshabilita la venta hasta el cierre de jornada; al abrir el siguiente dia operativo vuelve a evaluarse como disponible.
- **Bloqueo hasta habilitacion manual:** permanece suspendido indefinidamente hasta que personal autorizado lo reactive.
- **Ocultar de la carta digital (QR):** mantiene el registro interno en POS, pero lo retira temporalmente de la vista del cliente en la carta digital.
- **Registro de motivo interno:** campo obligatorio al bloquear (p. ej. falta de insumo, merma, equipo en mantenimiento), visible solo para personal interno.
- **Visualizacion de disponibles y agotados:** filtros rapidos (`Todos`, `Disponibles`, `Agotados`, `Ocultos QR`) y badges de estado diferenciados en cada tarjeta/fila.
- **Habilitacion nuevamente:** accion directa (`Reactivar venta`) para devolver el producto al estado `Disponible` en la sucursal activa.
- **Diferenciacion entre sucursales:** selector de sucursal en cabecera para mostrar y controlar el estado independiente (ej. agotado en Sucursal Centro, disponible en Sucursal Real Plaza).

## 2. Mock visual de referencia - Catalogo por sucursal
+----------------------------------------------------------------------------+
| CATALOGO POR SUCURSAL   [Sucursal: Local Principal v]   [Buscar plato...]  |
| Filtros: [Todos] [Disponibles] [Agotados] [Ocultos QR]                     |
+----------------------------------------------------------------------------+
| Arroz Chaufa de Pollo | S/ 18.00 | AGOTADO (Hasta fin de dia) | QR: Oculto |
|   Motivo interno: Sin pechuga de pollo   [Reactivar] [Editar bloqueo]      |
| Lomo Saltado          | S/ 24.00 | DISPONIBLE                 | QR: Visible|
|   [Bloquear venta]                                                         |
| Tallarin Saltado      | S/ 20.00 | AGOTADO (Manual)           | QR: Visible|
|   Motivo interno: Reposicion pendiente   [Reactivar] [Editar bloqueo]      |
+----------------------------------------------------------------------------+
