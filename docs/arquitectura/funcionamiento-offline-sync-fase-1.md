# Funcionamiento sin Conexion y Estado de Sincronizacion - Fase 1 (Observacion 6 - PR #33)

- **Rama:** `feature/fase-01-pos-ui`
- **Alcance:** Propuesta visual y reglas de comportamiento para SQLite local y sincronizacion API/MySQL (sin cambios en backend, MySQL, migraciones ni `RUTA_DB`).

## 1. Escenarios y senalizacion visual esperada
- **Conectado al servidor:** indicador verde (`API: En linea`), sin cola bloqueante; operaciones locales se envian con normalidad.
- **Sin conexion a internet:** indicador ambar/gris (`Modo local - Sin red`), habilitando ventas, mesas y cobros en SQLite local con aviso no intrusivo.
- **Operaciones pendientes de sincronizacion:** contador visible (`Pendientes: N` ventas/movimientos) en cola local hasta confirmar recepcion en servidor.
- **Sincronizacion en proceso:** estado animado/en curso (`Sincronizando...`) con deshabilitacion temporal solo del boton de reintento duplicado.
- **Error de sincronizacion:** insignia roja (`Error sync`), ultimo mensaje resumido, accion `Reintentar` y conservacion intacta de datos en SQLite.
- **Ultima sincronizacion exitosa:** sello de hora visible (p. ej. `Ult. sync: 23:54`) para auditar frescura de catalogos y cierres.
- **Pedidos web pendientes de recepcion o confirmacion:** badge destacado (`Web por confirmar: N`) con acceso rapido para aceptar/rechazar sin cortar la caja.

## 2. Mock visual de referencia - Barra de estado del POS
+-----------------------------------------------------------------------------------+
| SIS-Restaurant POS | [API: Sin red] [Pendientes: 3] [Ult. sync: 23:40] [Web: 2] |
| Aviso: Trabajando en SQLite local. Los cobros se sincronizaran al volver la red. |
| Acciones: [Reintentar sync] [Ver cola local] [Revisar pedidos web]              |
+-----------------------------------------------------------------------------------+
