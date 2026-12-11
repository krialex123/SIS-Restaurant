# Fase 01 — Adaptación y diseño

Plan operativo propuesto para revisión y autorización del Git Master. Días 1 a 6, lunes a sábado, 4 horas por día por integrante. Inicio: cuando Alexander confirme el alcance, integre la documentación y comunique el día 1. No hay fechas calendario ni asignaciones de cuentas todavía.

## Guías individuales

| Integrante | Guía | Enfoque | Capacidad |
|---|---|---|---:|
| Alexander | [Backend e infraestructura](alexander.md) | Arquitectura, datos, contratos, API mínima, revisión | 24 h |
| Integrante 2 | [POS e interfaz](integrante-02-pos.md) | Reutilización, rediseño WPF, prototipo de mesas | 24 h |
| Integrante 3 | [Web del comensal](integrante-03-web.md) | Diseño móvil, estructura y prototipo de carta/carrito | 24 h |

Total: 72 horas-persona. Las 24 h de cada guía incluyen coordinación, pruebas y revisión. Meta acelerada de 5 semanas: 4 de desarrollo y 1 de piloto; no es una promesa de entrega comercial.

## Hitos y dependencias

| Día | Coordinación del equipo |
|---|---|
| 1 | Ejecutar base actual, revisar alcance y acordar límites de trabajo. |
| 2 | Alexander publica borrador de contratos y arquitectura; integrantes 2 y 3 presentan diseños. |
| 3 | Aprobación de identidad visual y contratos mínimos; elegir tecnología web/API y estrategia de datos para la siguiente fase. |
| 4 | Prototipos conectables a datos de ejemplo; API inicial de prueba, si se aprobó el diseño. |
| 5 | Demostración cruzada y verificación de compatibilidad de contratos. |
| 6 | PRs revisados, pruebas, evidencias y cierre de fase; acordar tareas de Fase 2. |

Si un contrato se retrasa, usar un adaptador de prueba o datos ficticios conformes al último borrador, sin crear otra base operativa ni inventar un contrato definitivo. Registrar el bloqueo en el Issue. Distinguir prototipo de integración real.

## Reglas de coordinación

- Reutilizar el POS .NET/WPF/EF Core/SQLite existente; no renombrar toda la solución ni cambiar dependencias sin autorización.
- Alexander dirige contratos, esquema y migraciones comunes. Cada integrante desarrolla lógica, interfaz y pruebas de sus módulos. No editar simultáneamente archivos compartidos sin acuerdo.
- El integrante 2 define estilos del POS; el integrante 3 adapta la misma identidad a web. Alexander aprueba el diseño. MOD-18 (UI/UX) sigue siendo propuesta, no módulo formal aprobado; el trabajo de interfaz de esta fase se vincula a MOD-01, MOD-03, MOD-09 y MOD-10.
- Cada integrante dispone de 4 h/día. Reservar dentro de ese tiempo 10–15 min de coordinación diaria: avance, siguiente paso y bloqueos.
- Ramas propias desde main actualizado, PRs hacia main, sin push directo. Usar las [normas de contribución](../../../CONTRIBUTING.md) (desde la raíz, CONTRIBUTING.md) y la [Definition of Done](../../definition-of-done.md).
- Revisar alcance #3, comunicación #6 y planificación #7. Los números de PBI son preliminares; no son IDs de Issues.
- No usar datos reales, credenciales, cobros reales ni servicios pagados. No desarrollar todavía cocina avanzada, IA, facturación completa ni pagos reales.

## Verificación común

En Windows, desde raíz del repositorio:
```powershell
dotnet restore POS-CAFETERIA-G.slnx
dotnet build POS-CAFETERIA-G.slnx -c Release
docker compose --profile pruebas run --rm --build pruebas
```
Docker requiere Docker Desktop en ejecución. Para ejecutar POS: `dotnet run --project src/presentacion/PosCafeteria.Presentacion.csproj`. Usar datos de demostración aislados y verificar la ruta antes de ejecutar. Si no se dispone de Docker local, registrar la limitación y verificar CI remoto. En Fase 1 se verifica regresión y prototipos; las pruebas ATDD completas se amplían con las funcionalidades.

## Criterios de aprobación de fase

- [ ] Acuerdo de alcance, diseño visual, tecnología y contratos mínimos documentados.
- [ ] Base existente compila y conserva sus operaciones; CI obligatorio aprobado.
- [ ] Alexander demuestra API mínima de prueba (si aprobada) y entrega contrato y decisiones documentadas.
- [ ] Integrante 2 demuestra nuevo estilo POS y prototipo navegable de mesas.
- [ ] Integrante 3 demuestra prototipo web adaptable a móvil y recorrido QR/carta/carrito con datos ficticios.
- [ ] Se identifican claramente las partes simuladas, pendientes y dependencias para Fase 2.
- [ ] Evidencias, pruebas y PRs revisados por el Git Master.

No aprobar por cumplir la fecha si hay fallos críticos, regresiones o contratos incompatibles. Las funcionalidades de mesa/QR/carta reales corresponden a Fase 2.
