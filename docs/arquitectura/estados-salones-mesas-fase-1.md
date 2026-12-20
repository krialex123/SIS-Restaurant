# Clasificación Visual de Estados — Salones y Mesas (Fase 1)

- **Rama / PR:** `feature/fase-01-pos-ui` / PR #33.

## 1. Estado físico / operativo de la mesa
- **Disponible:** mesa libre para asignar.
- **Ocupada:** mesa con atención activa.
- **Reservada:** bloqueo programado.
- **Fuera de servicio:** mantenimiento o inhabilitación temporal.

## 2. Indicadores independientes (pedido y pago)
- **Pedido pendiente de aceptación** (salón o QR).
- **Pedido en preparación** (cocina/barra).
- **Pedido listo** (pendiente de entrega).
- **Pendiente de cobro** (saldo por liquidar; pagos parciales/múltiples en Fase 2).

## 3. Criterios de escala y legibilidad
- Botón **Cerrar** acotado a la derecha (`MinWidth="104"`, `Width="Auto"`).
- `ScrollViewer` horizontal en filtros de salón y vertical en `ListaMesas` (`WrapPanel` con tarjetas `240×172` mín.).
- `TextTrimming="CharacterEllipsis"` y `ToolTip` para nombres de salón extensos y numeraciones mixtas.