# Guía de contribución

## Antes de comenzar
Revisar README, alcance y módulos. Durante la planificación, aportar sugerencias y pruebas de concepto autorizadas; no implementar módulos sin un PBI/Issue aprobado. El Git Master coordina contratos compartidos, persistencia, integraciones y cambios de dependencias.

## Rama y cambios
1. Confirmar el Issue, alcance, criterios de aceptación y dependencias.
2. Actualizar main y crear una rama individual:
```powershell
git switch main
git pull --ff-only origin main
git switch -c feature/pbi-XX-descripcion
```
3. Desarrollar exclusivamente el alcance asignado. Usar commits pequeños: feat:, fix:, test:, docs:, ci:, refactor:.
4. Ejecutar pruebas y verificar los cambios:
```powershell
dotnet test tests/PosCafeteria.Tests/PosCafeteria.Tests.csproj -c Release
dotnet build POS-CAFETERIA-G.slnx -c Release
git status
git diff
```
5. Agregar solo los archivos propios, hacer commit y publicar la rama:
```powershell
git add <archivos>
git commit -m "feat: descripcion del cambio"
git push -u origin feature/pbi-XX-descripcion
```
6. Abrir PR a main, vincular Issue (Closes #N solo si lo resuelve por completo), usar plantilla y aportar evidencia. Resolver observaciones y actualizar la rama según sea necesario.

## Reglas obligatorias
- No hacer push directo a main, force push ni modificaciones a ramas ajenas sin coordinación.
- El Git Master es el único autorizado a integrar en main. El bypass del administrador solo aplica a la regla de actualización; la regla de calidad no tiene excepciones.
- No alterar pruebas para ocultar fallos. Agregar escenarios ATDD y pruebas de regresión cuando corresponda.
- No incluir secretos, tokens, datos personales, credenciales, bases reales o archivos bin/obj/.vs.
- Cambios de esquema, contratos, pagos o autenticación requieren coordinación previa y estrategia de migración/recuperación.
- Mantener compatibilidad con el POS existente y documentar cualquier cambio de comportamiento.
- No contratar servicios, activar costos ni usar datos reales en pruebas de concepto sin aprobación.

## Revisión
El autor explica cambios, riesgos, pruebas y pasos para reproducir. La aprobación de checks no sustituye la revisión humana. El Git Master decide el merge y prefiere Squash and merge. Ver [Definition of Done](docs/definition-of-done.md).
