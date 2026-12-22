# Múltiples Comensales y Modalidades de Cobro — Fase 1 (Observación 4 · PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Alcance:** Propuesta visual, simulación interactiva en `MesasWindow` y reglas de comportamiento esperado (sin cambios en backend, MySQL, migraciones ni `RUTA_DB`).

## 1. Representación visual en el POS
- **Cabecera de mesa/atención:** identificador de mesa, salón, estado de ocupación, estado QR, estado de preparación, estado de pago, consumo total, monto pagado y saldo pendiente.
- **Agrupación por atención:** panel lateral de detalle de mesa (`360 px`, sin recortes) con tarjetas por pedido individual (`Comensal`, `Número`, `Descripción`, `Importe`, `Pagado`, `Saldo`, casilla de selección y estado de cobro).
- **Modalidades de cobro (Fase 2):** acciones diferenciadas para cobro individual, cobro agrupado de seleccionados y cobro completo del saldo pendiente.

## 2. Reglas de estado y prevención de duplicados
- **Pedidos pagados:** identificados visualmente como `Pagado · Excluido` con casilla deshabilitada y fuera de la selección de cobro.
- **Bloqueo de cobro duplicado:** deshabilitar cobro directo sobre pedidos ya pagados y validar el conjunto pendiente al iniciar el cobro agrupado o total.
- **Pagos parciales + nuevos pedidos:** un pago parcial liquida solo lo abonado y conserva el saldo pendiente (ej. `P-103` en `M-04`: importe `S/ 28.00`, pagado `S/ 14.00`, saldo `S/ 14.00`); los pedidos posteriores se anexan a la misma atención como `Pendiente de cobro`.

## 3. Ejemplo implementado en `M-04` (`MesasWindow`)
- **4 comensales y 5 pedidos** (incluidos los 2 pedidos de Ana):
  - `P-101` · Comensal 1 (Ana) · Entrada + Bebida · Importe `S/ 32.00` · Pagado `S/ 32.00` · Saldo `S/ 0.00` (**Pagado · Excluido de selección**).
  - `P-104` · Comensal 1 (Ana) · Fondo principal · Importe `S/ 48.00` · Pagado `S/ 0.00` · Saldo `S/ 48.00` (seleccionable).
  - `P-102` · Comensal 2 (Luis) · Plato + Refresco · Importe `S/ 40.00` · Pagado `S/ 0.00` · Saldo `S/ 40.00` (seleccionable).
  - `P-103` · Comensal 3 (Carla) · Menú ejecutivo · Importe `S/ 28.00` · Pagado `S/ 14.00` · Saldo `S/ 14.00` (seleccionable, pago parcial).
  - `P-105` · Comensal 4 (Diego) · Plato a la carta · Importe `S/ 54.00` · Pagado `S/ 0.00` · Saldo `S/ 54.00` (seleccionable).
- **Totales visibles:** Consumo **S/ 202.00** · Pagado **S/ 46.00** · Pendiente **S/ 156.00** · Excluidos (pagados): `1`.
- **Seleccionado para cobrar (inicial):** **S/ 156.00**.
- **Selección editable:** cada pedido pendiente o parcial tiene casilla editable (`EstaSeleccionadoParaCobro`, `TwoWay`); `P-101` está deshabilitado (`PuedeSeleccionarseParaCobro = false`). Al desmarcar todos, el importe seleccionado es **S/ 0.00**. Ver `revision-final-fase-1-pr33.md`.

## 4. Trazabilidad de referencia (Observaciones 2 y 3)
- Estados de mesa y grilla: `docs/arquitectura/estados-salones-mesas-fase-1.md`.
- Bocetos y bandeja de caja: `docs/arquitectura/bocetos-catalogo-caja-fase-1.md`.

## 5. Mock visual de referencia - Mesa 5 (4 comensales)
Leyenda de casillas: `[-]` excluido (pagado, no seleccionable) · `[ ]` pendiente disponible para seleccionar · `[x]` seleccionado para cobrar.

```text
+------------------------------------------------------------------------------+
| MESA 05 - Salon Principal - Atencion #AT-501           [4 pedidos - Activa]  |
| Consumo: S/ 124.00   Pagado: S/ 32.00   Saldo pendiente: S/ 92.00            |
+------------------------------------------------------------------------------+
| [-] #PED-101 - QR Comensal 1 | 2x Cafe, 1x Tostada | S/ 32.00 | PAGADO       |
| [ ] #PED-102 - QR Comensal 2 | 1x Menu, 1x Jugo    | S/ 34.00 | PENDIENTE    |
| [ ] #PED-103 - QR Comensal 3 | 1x Sandwich, 1x Te  | S/ 26.00 | PENDIENTE    |
| [ ] #PED-104 - QR Comensal 4 | 1x Postre, 1x Cafe  | S/ 32.00 | PENDIENTE    |
+------------------------------------------------------------------------------+
| [Cobrar seleccion (S/ 0.00)]          [Cobrar mesa completa (S/ 92.00)]      |
```
