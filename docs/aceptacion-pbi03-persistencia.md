# Pruebas de aceptación automatizadas - PBI-03 Persistencia SQLite

## Información general

- Issue: #3
- Rama: feature/pbi-03-persistencia-sqlite
- Responsable: Infraestructura y persistencia
- Herramientas: xUnit, EF Core y SQLite
- Línea base: 38 pruebas aprobadas, 0 fallidas.
- Clasificación: pruebas de aceptación automatizadas mediante integración con SQLite real.

## Aclaración metodológica

Los seis escenarios de aceptación fueron definidos tomando como referencia los criterios establecidos en la guía local operativa v3.

Las funcionalidades de persistencia ya estaban implementadas antes de incorporar estas pruebas automatizadas. Por lo tanto, los escenarios no guiaron el desarrollo original del comportamiento.

Estas pruebas se clasifican como pruebas de aceptación automatizadas mediante integración con SQLite y no como ATDD estricto.

No se dispone de evidencia de un ciclo ATDD previo a la implementación original. No se presenta evidencia retrospectiva inexistente.

## Evidencia disponible

| Commit | Descripción |
|---|---|
| 56853b3 | Configuración CI de la entrega previa de persistencia PBI-03. |
| 30d265d | Integración del PR #28 en la rama de dominio. |
| 14a0004 | Integración del PR #23 en main. |
| 6624eae | Incorporación de las seis pruebas automatizadas de persistencia. |

La secuencia de commits evidencia que estas seis pruebas fueron incorporadas después de la implementación de las funcionalidades de persistencia.

## Escenarios de aceptación

### CA-01: Persistir categoría y producto

Dado que existe la categoría Bebidas
Cuando se registra Agua con precio de S/ 3.00
Entonces se recupera el producto con su categoría
Y conserva su identificador y precio
Y su stock inicial es cero.

### CA-02: Actualizar producto

Dado que existe un producto registrado
Cuando se modifica su nombre y precio
Entonces los nuevos datos permanecen guardados
Después de cerrar y abrir un nuevo contexto.

### CA-03: Desactivar y reactivar producto

Dado que existe un producto activo
Cuando se desactiva
Entonces su estado queda guardado
Y su registro no se elimina
Cuando se reactiva
Entonces recupera su estado activo.

### CA-04: Desactivar categoría

Dado que existe una categoría con productos
Cuando se desactiva la categoría
Entonces sus productos permanecen registrados
Y se conservan sus relaciones.

### CA-05: Categoría inexistente

Dado un identificador de categoría inexistente
Cuando se intenta guardar un producto asociado
Entonces SQLite rechaza la operación
Y no se guarda el producto.

### CA-06: Eliminar categoría referenciada

Dado que existe una categoría asociada a productos
Cuando se intenta eliminar la categoría
Entonces SQLite rechaza la eliminación
Y conserva los registros existentes.

## Cobertura previa

- Conservación del precio histórico.
- Migración y protección de datos históricos.
- Persistencia después de cerrar la conexión.
- Activación de claves foráneas.

## Resultados de las pruebas de aceptación

| ID | Escenario | Resultado |
|---|---|---|
| CA-01 | Persistir categoría y producto | Aprobado |
| CA-02 | Actualizar producto | Aprobado |
| CA-03 | Desactivar y reactivar producto | Aprobado |
| CA-04 | Desactivar categoría | Aprobado |
| CA-05 | Categoría inexistente | Aprobado |
| CA-06 | Eliminar categoría referenciada | Aprobado |

## Evidencias históricas de ejecución

| Entorno | Total | Aprobadas | Fallidas | Omitidas |
|---|---:|---:|---:|---:|
| Línea base local | 38 | 38 | 0 | 0 |
| Nuevas pruebas de aceptación locales | 6 | 6 | 0 | 0 |
| .NET local | 44 | 44 | 0 | 0 |
| Docker local | 44 | 44 | 0 | 0 |
| Docker CI - GitHub Actions | 54 | 54 | 0 | 0 |

Las 44 pruebas corresponden a la ejecución local realizada durante la incorporación de las seis pruebas de persistencia.

Las 54 pruebas corresponden a la ejecución de Docker CI sobre la combinación con main, según el resultado confirmado por el Git Master durante la revisión del PR.

Ambos resultados corresponden a versiones distintas del proyecto y se conservan como evidencia histórica.

## Comandos ejecutados

### Ejecución original

- dotnet test --filter "FullyQualifiedName~Pbi03PersistenciaATDDTests"
- dotnet test
- docker compose --profile pruebas build
- docker compose --profile pruebas run --rm pruebas

El nombre original de la clase se conserva en esta sección únicamente como evidencia histórica.

### Validación posterior a la reclasificación

- dotnet test --filter "FullyQualifiedName~Pbi03PersistenciaAceptacionTests"
- dotnet test

Las pruebas volvieron a ejecutarse satisfactoriamente después de corregir su clasificación.

## Alcance y limitaciones

Las seis pruebas utilizan SQLite real, bases de datos temporales independientes y las migraciones existentes del proyecto.

No se modificaron las entidades del dominio, las migraciones existentes, la interfaz WPF ni las pruebas anteriores.

Las pruebas verifican exclusivamente criterios de aceptación correspondientes a la capa de persistencia.

## Funcionalidades pendientes

- Rechazo de ventas con productos inactivos.
- Validación de permisos.
- Integración con la interfaz WPF.
- Aceptación integral del PBI-03.

El Issue #3 permanece abierto.

## Conclusión

Se incorporaron seis pruebas de aceptación automatizadas mediante integración con SQLite, posteriores a la implementación de las funcionalidades de persistencia.

Se conservaron las 38 pruebas anteriores y los resultados históricos de 44 pruebas aprobadas en el entorno local y Docker, además de las 54 pruebas aprobadas en la ejecución integrada de GitHub Actions.

No se declara cumplimiento de ATDD estricto.

La aprobación de esta entrega parcial queda sujeta a la nueva revisión del Git Master y a la validación del commit de corrección en GitHub Actions.
