# Mapa de Cambios — Día 5 (SIS-Restaurant POS)

- **Rama:** `feature/fase-01-pos-ui`
- **Alcance:** Bocetos WPF de Catálogo y Caja, alineación de contratos y estilos sin alterar el flujo SQLite (`RUTA_DB`).

## Tabla de transición (WPF actual → Fase 2)

| Módulo / Archivo | Estado actual (`feature/fase-01-pos-ui`) | Boceto / Entregable Día 5 | Contrato / Destino Fase 2 | Riesgos / Notas |
| :--- | :--- | :--- | :--- | :--- |
| **Salones y mesas** (`MesasWindow.xaml`) | 10 mesas ficticias + filtro por salón (`c314444`) | Vista demo integrada en `MainWindow` | Consumir `GET /salones`, `GET /mesas` y apertura/cierre QR | Retoque menor: botón `Cerrar` estirado en cabecera |
| **Catálogo** (`src/presentacion/bocetos/CatalogoBocetoWindow.*`) | Grilla local con `ACTIVO`/`INACTIVO`, stock y filtro de carta | Badges `Disponible`, `Agotado`, `Bloqueado` + filtro/búsqueda | Mapear `id`, `nombre`, `precio`, `stock`, `disponible`, `bloqueadoSync`, `motivoBloqueo` | No mutar stock/precio local sin confirmar sync |
| **Caja** (`src/presentacion/bocetos/CajaBocetoWindow.*`) | Cobro local + modal multiventa/cliente | Bandeja de cuentas (`Local`, `Mesa`, `QR`) + resumen previo | Conciliar sesión/orden antes de emitir comprobante | Mantener `RUTA_DB` sin migración automática ni correlativos alterados |
| **Estilos y UTF-8** (`MainWindow.xaml/.cs`) | Mojibake reparado (`33d10ee`) | Paleta `#991B1B`, `#FEE2E2`, `CornerRadius="8"`, UTF-8 sin BOM | Unificar botones de navbar y fijar `.gitattributes` | Retoque menor: contraste/espaciado de `Salones (Demo)` |

## Pendientes heredados anotados
- `MesasWindow`: ajustar ancho del botón `Cerrar` y separación de `Seleccionar` en `Sin consumo`.
- `MainWindow`: alinear contraste y margen del botón `Salones (Demo)` respecto al usuario.