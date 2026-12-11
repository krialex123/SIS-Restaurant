# Guía individual — Alexander | Fase 01

**Rol:** Git Master, backend e infraestructura. **Duración:** 6 días × 4 h = 24 h.  
**Referencias:** MOD-01 #8, MOD-11 #18, MOD-12 #19, MOD-14 #21, MOD-17 #24; investigaciones #4, #5, #6; planificación #3, #7. En esta fase se trabaja solo en bases y evaluación, no se implementan todos estos módulos.

## Objetivo

Asegurar que POS y web tengan un contrato común y puedan avanzar sin duplicar lógica, almacenamiento ni integraciones. Mantener el POS existente ejecutable.

## Plan diario

| Día | Actividades (incluyen coordinación y pruebas) | Entregable verificable | Horas |
|---|---|---|---:|
| 1 | Ejecutar solución y CI; inventariar dominio, servicios, persistencia y puntos de extensión. Revisar alcance con el equipo. | Informe breve de base, riesgos y decisiones pendientes. | 4 |
| 2 | Diseñar modelo conceptual de salón, mesa, QR, catálogo, pedido, detalle y pago; definir estados separados de pedido/pago; publicar borrador de contratos. | Diagrama y contrato v0.1 compartido. | 4 |
| 3 | Comparar opciones de comunicación y almacenamiento; acordar acceso de POS/web, HTTPS, aislamiento de pruebas, errores, seguridad e identificadores; aprobar contratos y diseño UI con los demás. | Registro de decisiones (ADR) y contrato acordado. | 4 |
| 4 | Implementar estructura mínima de API si fue aprobada; endpoint de salud y una lectura de catálogo o mesa con datos de prueba. No hacer migraciones definitivas sin coordinación. | API ejecutable con instrucciones y respuesta de ejemplo. | 4 |
| 5 | Alinear adaptadores del POS y web; revisar persistencia y estrategia de reintentos. Comparar brevemente opciones de pagos y facturación (sandbox, costos y requisitos). | Demostración técnica, comparación preliminar y lista de dependencias. | 4 |
| 6 | Ejecutar pruebas, revisar PRs, resolver discrepancias de contratos, documentar pendientes y preparar Fase 2. | Evidencias, PR propio y decisión de aprobación de fase. | 4 |
| | **Total** | | **24** |

## Contrato mínimo a entregar

Definir nombres y tipos de campos, identificadores, moneda e importes, estado/errores, ejemplos ficticios, permisos y responsable por operación. Incluir lectura de catálogo y validación de mesa/QR como primeros contratos; describir registro de pedido y consulta/cobro para fases posteriores. El servidor valida precios y disponibilidad. No almacenar datos completos de tarjeta ni CVV. El cliente no marca pagos como confirmados.

## Límites de responsabilidad

Alexander aprueba cambios de esquema y contratos, no programa todas las interfaces ni toda la lógica de los compañeros. Las migraciones, proveedor de pagos/facturación y decisión de persistencia centralizada se aprueban antes de construir dependencias definitivas.

## Criterios de aceptación

- [ ] Borrador de contrato compartido al día 2 y versión acordada al día 3.
- [ ] Arquitectura y modelo conceptual revisados; dudas y decisiones registradas.
- [ ] API mínima ejecutable si se aprueba, con prueba de salud y lectura o explicación del bloqueo.
- [ ] POS base mantiene compilación y pruebas; se registra número real de pruebas ejecutadas.
- [ ] Comparación preliminar de proveedores, sin contratar ni usar credenciales reales.
- [ ] PR, CI y evidencias revisados; Fase 2 preparada.

## Entrega

Rama sugerida: `feature/fase-01-backend`. Documentación técnica nueva en `docs/arquitectura/` (propuesta); código de API en ubicación acordada por el equipo. No crear estructuras definitivas hasta aprobar el diseño. Vincular Issue de fase y módulos afectados; no cerrar módulos completos por esta entrega.
