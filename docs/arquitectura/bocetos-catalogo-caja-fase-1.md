# Bocetos de Catálogo y Caja — Fase 1 (Observación 3 · PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Archivos verificados:** `src/presentacion/bocetos/CatalogoBocetoWindow.xaml(.cs)` y `CajaBocetoWindow.xaml(.cs)`

## 1. Cómo visualizar o ejecutar ambos bocetos
1. Compilar en `Release` (sin migraciones ni cambios de esquema): `dotnet build -c Release`.
2. Ejecutar con base aislada: `$env:RUTA_DB = "C:\Users\Cesar\AppData\Local\Temp\sis_restaurant_diagnostico.db"` y luego `dotnet run --project src\presentacion\PosCafeteria.Presentacion.csproj -c Release --no-build`.
3. Abrir `CatalogoBocetoWindow` y `CajaBocetoWindow` desde el flujo de prototipo/UI (o instanciarlos en entorno de prueba local).

## 2. Simulado vs. operaciones reales
- **Bocetos:** colecciones/estados ficticios en memoria, filtros y conciliación simulada, sin tocar SQLite, ventas, stock ni caja.
- **Operación real (Fase 2):** consultas y transacciones persistidas, emisión de comprobantes, apertura/cierre de caja y descuento de stock.

## 3. Verificación de no alteración
- Auditoría con `Select-String` sobre `*Boceto*.xaml.cs` confirmó ausencia de escritura directa a ventas, stock o caja.

## 4. Diseño de la futura bandeja de pedidos en caja
- Número de pedido; sucursal, salón y mesa; origen (`POS`, `QR`, `Para llevar`, `Delivery`).
- Hora de recepción, tiempo transcurrido, estado del pedido, estado del pago, importe total y observaciones del cliente.
- Búsqueda por mesa o número de pedido, filtros por estado, aceptación/rechazo con motivo obligatorio y destaque de pendientes de cobro.

## 5. Evidencias visuales
- `docs/evidencias/fase-01/despues/catalogo_boceto_nuevo.png`
- `docs/evidencias/fase-01/despues/caja_boceto_nuevo.png` (complementa `caja.png`)
