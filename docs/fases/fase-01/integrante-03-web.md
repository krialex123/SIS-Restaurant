# Guía individual — Integrante 3 | Fase 01

**Rol:** responsable de la aplicación web del comensal. **Duración:** 6 días × 4 h = 24 h.  
**Módulos a cargo:** MOD-05 #12, MOD-09 #16, MOD-10 #17. Participa en QR de MOD-03 #10 y pago de MOD-11 #18 solo desde la interfaz cliente.

## Objetivo

Preparar una aplicación web móvil y un recorrido navegable de carta y carrito con datos de prueba, compatible con los contratos del backend. No instalar aplicaciones en el celular del cliente.

## Plan diario

| Día | Actividades (incluyen coordinación y pruebas) | Entregable verificable | Horas |
|---|---|---|---:|
| 1 | Revisar alcance, recorrido del cliente y alternativas web. Identificar necesidades de QR, catálogo, carrito y pago. | Diagrama de recorrido y propuesta breve de tecnología. | 4 |
| 2 | Diseñar pantallas de carta, detalle de producto, carrito y confirmación; acordar identidad visual con integrante 2 y revisar contratos del backend. | Bocetos móviles y propuesta de componentes. | 4 |
| 3 | Tras aprobación de tecnología, crear proyecto web mínimo, rutas, estilos, configuración de entorno y datos ficticios aislados. | Proyecto ejecutable con instrucciones y navegación inicial. | 4 |
| 4 | Implementar prototipo de carta adaptable: categorías, platos, precios, imágenes de prueba, disponibilidad y contexto de mesa simulado; preparar cliente de API según contrato. | Carta navegable desde navegador móvil. | 4 |
| 5 | Prototipo de carrito: agregar/quitar, cantidades, notas, subtotal visual, confirmación simulada y elección visual de medio de pago. Revisar integración mínima de lectura si API disponible. | Recorrido QR/carta/carrito demostrado, indicando simulaciones. | 4 |
| 6 | Probar en tamaños móviles y navegadores disponibles; corregir problemas, documentar comandos y limitaciones, ejecutar pruebas propias y publicar PR. | Video/capturas, resultados de pruebas y PR listo para revisar. | 4 |
| | **Total** | | **24** |

## Alcance técnico mínimo

- Diseño mobile-first, navegación simple y controles táctiles legibles.
- Datos ficticios claramente señalados; contrato de lectura compartido con Alexander.
- Contexto de mesa de ejemplo; no generar credenciales ni tokens de producción.
- Carrito prototipo con cantidades y observaciones. Los importes son ilustrativos hasta su validación por backend.
- No cobrar, registrar ventas reales ni confirmar pagos desde frontend. No implementar pasarela, persistencia paralela ni backend duplicado. QR válido y catálogo real corresponden a Fase 2; pedido persistente a Fase 3.

## Coordinación y archivos

Ubicación web propuesta: `src/web/`, pendiente de aprobación de tecnología y estructura. No introducir dependencias al POS ni modificar la solución .NET sin coordinación. Alexander define contratos, seguridad y API; el integrante 2 administra mesas y catálogo. Usar un cliente/adaptador para reemplazar datos simulados por API aprobada posteriormente. Documentar build y pruebas web; el CI actual cubre Docker y Windows de la base, no necesariamente web. Proponer su ampliación antes de considerar verificadas las pruebas web en CI.

## Criterios de aceptación

- [ ] Dado un celular o emulación móvil, cuando abre la carta de prueba, entonces puede leer categorías, platos y precios sin desplazamiento horizontal.
- [ ] Dado un producto de ejemplo disponible, cuando cambia su cantidad en el carrito, entonces se actualiza el subtotal visual.
- [ ] Dado un producto no disponible, cuando intenta agregarlo, entonces el prototipo lo impide.
- [ ] Dado un contexto de mesa de prueba, cuando navega entre carta y carrito, entonces conserva el contexto.
- [ ] La confirmación y elección de pago están identificadas como demostración, no como transacción real.
- [ ] Instrucciones de arranque reproducibles, pruebas y evidencias; PR revisado y checks de base aprobados.

## Entrega

Rama sugerida: `feature/fase-01-web`. PR vinculado al Issue de fase y #12/#16/#17. Incluir tecnología aprobada, comandos, capturas móviles, pruebas y pendientes de integración. No cerrar módulos por finalizar solo el prototipo.
