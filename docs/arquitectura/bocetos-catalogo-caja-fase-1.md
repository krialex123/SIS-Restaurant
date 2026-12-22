# Bocetos de Catálogo y Caja — Fase 1 (Observación 3 · PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Archivos verificados:** `src/presentacion/bocetos/CatalogoBocetoWindow.xaml(.cs)`, `src/presentacion/bocetos/CajaBocetoWindow.xaml(.cs)`, `src/presentacion/MesasWindow.xaml(.cs)` y `src/presentacion/App.xaml.cs`

## 1. Ruta reproducible desde una copia limpia (requisitos y comandos exactos)

### Requisitos previos
- Windows 10/11 con escritorio gráfico (WPF `net10.0-windows`).
- SDK de .NET 10 instalado (`dotnet --version`).
- Copia limpia del repositorio en la rama `feature/fase-01-pos-ui`.
- **Nota:** los comandos en modo demostración (`--demo-*`) **no requieren `RUTA_DB` ni base SQLite** y no modifican ventas, existencias ni caja.

### Paso 1: Compilar la solución en `Release`
```powershell
dotnet build POS-CAFETERIA-G.slnx -c Release --no-incremental
```

### Paso 2A: Abrir los bocetos directamente desde consola (modo demostración, sin SQLite)
- **Salones y mesas (incluye botones para abrir ambos bocetos):**
  ```powershell
  dotnet run --project src\presentacion\PosCafeteria.Presentacion.csproj -c Release --no-build -- --demo-mesas
  ```
- **Boceto de Caja (`CajaBocetoWindow`):**
  ```powershell
  dotnet run --project src\presentacion\PosCafeteria.Presentacion.csproj -c Release --no-build -- --demo-boceto-caja
  ```
- **Boceto de Catálogo (`CatalogoBocetoWindow`):**
  ```powershell
  dotnet run --project src\presentacion\PosCafeteria.Presentacion.csproj -c Release --no-build -- --demo-boceto-catalogo
  ```

### Paso 2B: Abrir los bocetos desde la interfaz gráfica del POS
1. Con una base SQLite aislada (`$env:RUTA_DB = "<ruta_copia_aislada.db>"`), iniciar el POS:
   `dotnet run --project src\presentacion\PosCafeteria.Presentacion.csproj -c Release --no-build`
2. Iniciar sesión y hacer clic en el botón **`Salones`** en la barra superior de `MainWindow`.
3. En el encabezado de **`Salones y Mesas (Simulación)`**, hacer clic en:
   - **`Boceto Caja (Demo)`** para abrir `CajaBocetoWindow`.
   - **`Boceto Catálogo (Demo)`** para abrir `CatalogoBocetoWindow`.

## 2. Simulado vs. operaciones reales
- **Bocetos:** colecciones y estados ficticios en memoria, filtros y conciliación simulada, sin tocar la base local, ventas, existencias ni caja.
- **Operación real (Fase 2):** consultas y transacciones persistidas, emisión de comprobantes, apertura/cierre de caja y descuento de stock.

## 3. Verificación de no alteración
- `CajaBocetoWindow` y `CatalogoBocetoWindow` no reciben ni instancian servicios de persistencia, inventario, ventas ni caja.
- Las pruebas automatizadas (`RevisionPr33Fase1Tests`) verifican la existencia de los accesos en modo demostración en UI y CLI.

## 4. Diseño de la futura bandeja de pedidos en caja
- Número de pedido; sucursal, salón y mesa; origen (`POS`, `QR`, `Para llevar`, `Delivery`).
- Hora de recepción, tiempo transcurrido, estado del pedido, estado del pago, importe total y observaciones del cliente.
- Búsqueda por mesa o número de pedido, filtros por estado, aceptación/rechazo con motivo obligatorio y destaque de pendientes de cobro.

## 5. Evidencias visuales
- `docs/evidencias/fase-01/despues/catalogo_boceto_window.png`
- `docs/evidencias/fase-01/despues/caja_boceto_window.png` (complementa `caja.png`)

## 6. Revisión final de Fase 1
- `CajaBocetoWindow` recibe la cuenta simulada de la mesa seleccionada en `MesasWindow` (misma mesa, pedidos, saldos e importe seleccionado). Sin mesa seleccionada o con `--demo-boceto-caja`, muestra la cuenta por defecto `M-04` como vista simulada de demostración.
- `--demo-mesas --tamano 1280x720` (o `1366x768`, `1920x1080`) fija el tamaño inicial de `MesasWindow`.
