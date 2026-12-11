# Guía individual — Integrante 2 | Fase 01

**Rol:** responsable del POS de escritorio e interfaz WPF. **Duración:** 6 días × 4 h = 24 h.  
**Módulos a cargo:** MOD-02 #9, MOD-03 #10, MOD-04 #11, MOD-06 #13 (por evaluar), MOD-07 #14, MOD-08 #15, MOD-13 #20, MOD-16 #23. Participa en MOD-01 #8 para rediseño. En esta fase se enfoca en interfaz y prototipo de mesas.

## Objetivo

Modernizar el POS heredado de Cafetería sin romper sus funciones y preparar una interfaz coherente para las nuevas operaciones del restaurante.

## Plan diario

| Día | Actividades (incluyen coordinación y pruebas) | Entregable verificable | Horas |
|---|---|---|---:|
| 1 | Ejecutar el POS con datos de prueba; identificar ventanas, navegación, estilos y funciones existentes. Capturar estado inicial. | Inventario de pantallas y lista priorizada de mejoras. | 4 |
| 2 | Proponer identidad visual: colores, tipografía, botones, iconos, tablas y mensajes; diseñar login, menú principal y boceto de mesas. Coordinar con integrante 3. | Prototipo o bocetos y guía visual breve. | 4 |
| 3 | Tras aprobación, implementar estilos reutilizables en WPF; adaptar inicio de sesión y estructura de navegación, conservando autenticación y permisos existentes. | Login y menú navegable con estilos comunes. | 4 |
| 4 | Mejorar estructura del panel principal; crear prototipo navegable de salones y mesas con datos ficticios, identificadores y estados acordados. | Pantalla inicial de mesas con filtro por salón. | 4 |
| 5 | Preparar adaptación visual del catálogo y la caja mediante bocetos/componentes, sin reescribir ventas. Revisar datos de ejemplo con Alexander y compatibilidad visual con web. | Demostración de interfaz y mapa de cambios para Fase 2. | 4 |
| 6 | Verificar login, navegación y ventas existentes; ejecutar build/pruebas; corregir problemas, documentar estilos y publicar PR. | Capturas/video, resultados de prueba y PR listo para revisar. | 4 |
| | **Total** | | **24** |

## Alcance visual mínimo

- Inicio de sesión y menú principal modernizados.
- Paleta, tipografía, tamaños, estados de botones, tablas y formularios coherentes; contraste y legibilidad.
- Prototipo de salones/mesas navegable: listado, filtro de salón y estados acordados; datos de prueba claramente identificados.
- Bocetos de catálogo y recepción de pedidos para orientar la siguiente fase.
- No implementar reservas, IA, QR definitivo, gestión real de mesas ni cocina en esta fase. No sustituir la lógica existente por simulaciones.

## Coordinación y archivos

Trabajar principalmente en `src/presentacion/`, revisar App.xaml, EstilosVentanas.xaml y las ventanas existentes antes de editar. No tocar contratos, esquema SQLite, migraciones ni servicios compartidos sin autorización de Alexander. Los datos de prueba para mesas deben estar aislados de las operaciones reales. Coordinar diseño y formato QR con integrante 3.

## Criterios de aceptación

- [ ] Dado un usuario válido, cuando inicia sesión, entonces conserva el acceso según permisos actuales.
- [ ] Dado un usuario no autorizado, cuando intenta acceder, entonces se mantiene el rechazo existente.
- [ ] Dado el nuevo menú, cuando navega por módulos existentes, entonces puede abrir las funciones que tenía antes.
- [ ] Dado un salón de ejemplo, cuando lo selecciona en el prototipo, entonces aparecen las mesas de ese salón sin alterar datos reales.
- [ ] Se muestran capturas del antes/después y se documentan elementos visuales compartidos.
- [ ] Build y pruebas existentes sin regresiones; CI aprobado y PR revisado.

## Entrega

Rama sugerida: `feature/fase-01-pos-ui`. Entregar PR con capturas, prueba de navegación y cambios, instrucciones de ejecución, limitaciones del prototipo y referencias al Issue de fase y #8/#10. No cerrar MOD-03: sus operaciones persistentes se completarán en Fase 2.
