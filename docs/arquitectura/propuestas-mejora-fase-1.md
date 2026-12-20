# Propuestas de Mejora y Nuevas Funcionalidades - Fase 1 (Observacion 8 - PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Alcance:** Recomendaciones de escritorio y operacion diaria para evaluacion conjunta en fases posteriores (sin cambios en backend, MySQL, migraciones ni `RUTA_DB`).

## 1. Respuestas a las 17 preguntas operativas y de UI
1. **Rapidez del cajero:** atajos de teclado, foco automatico en buscador y confirmacion rapida en cobros habituales.
2. **Pantalla principal:** barra compacta con acciones primarias y menu secundario para evitar saturacion.
3. **Pedidos desde celulares:** bandeja/contador `Web: N` agrupado por mesa con vista previa y acciones `Aceptar`/`Rechazar`.
4. **Notificaciones sin interrupcion:** aviso no modal y badge actualizado sin robar foco de una venta en curso.
5. **Mesa con pedidos y estados mixtos:** cabecera con saldo pendiente/pagado y subfilas con bloqueo visual en ya pagados.
6. **Traslado entre mesas:** selector de destino con filtro de estado y registro opcional de motivo.
7. **Division de cuentas:** vista de subcuentas con movimiento de items y calculo en tiempo real.
8. **Solo administradores:** anulaciones, reapertura de caja, ajustes de inventario, descuentos fuera de rango y permisos.
9. **Prevencion de cobro doble:** bloqueo en modal, estado transitorio, idempotencia y revalidacion de saldo.
10. **Pantallas tactiles:** controles de 44-48 px, separacion de acciones destructivas y teclado numerico amplio.
11. **Sin conexion:** indicador persistente `Modo local (SQLite)`, cola visible y continuidad de cobro local.
12. **Indispensable en inicio:** cajero/turno, sucursal, estado de sync/cola, mesas ocupadas y accesos principales.
13. **Eliminar/simplificar:** ocultar marcas de prueba en operacion, consolidar catalogos y agrupar ajustes.
14. **Nuevas funcionalidades:** modificadores rapidos, comandas por estacion, precuenta, union de mesas y corte parcial.
15. **Situaciones pendientes:** propinas, pedidos mixtos, credito/factura, devolucion parcial y fallo de impresora.
16. **Servicios del backend:** cola idempotente de sync, disponibilidad por sucursal, vinculacion QR-POS y auditoria.
17. **Diseno comercial:** interfaz clara de alto contraste, montos tabulares y estados sobrios sin ruido visual.

## 2. Propuestas principales (ficha estructurada)
- **Cobro multi-comensal y anti-duplicados (Prioridad: Alta):** Problema: cobros duplicados/mezcla en mesas QR. Solucion: agrupacion por atencion e idempotencia. Dependencias: Ventas, Caja, API/Sync.
- **Notificacion no invasiva QR (Prioridad: Alta):** Problema: cortes en caja activa. Solucion: toast no modal + contador. Dependencias: QR/Web, UI.
- **Bloqueo por sucursal (Prioridad: Media-Alta):** Problema: venta sin insumos. Solucion: estados temporales, ocultamiento QR y motivo interno. Dependencias: Catalogo, Inventario, API.
- **Division de cuentas y traslado (Prioridad: Media):** Problema: reemisiones manuales. Solucion: subcuentas y movimiento entre mesas. Dependencias: Mesas, Comandas, Facturacion.
- **Controles RBAC y auditoria (Prioridad: Alta):** Problema: exposicion de acciones criticas. Solucion: permisos por rol y bitacora. Dependencias: Auth, Auditoria.
