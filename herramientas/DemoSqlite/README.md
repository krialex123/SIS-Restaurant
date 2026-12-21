# Pruebas locales de caja con SQLite

En Windows con .NET 10, desde la raíz del repositorio, ejecuta en PowerShell:

```powershell
.\scripts\preparar-demo.ps1 -Abrir
```

Sin -Abrir solo se genera la base. Cada ejecución crea otra carpeta en
%LOCALAPPDATA%\SIS-Restaurant\demo. Guarda la ruta y las claves de admin,
cajero1 y cajero2, que se generan en tu equipo. No las publiques ni compartas la base.
Para continuar en la misma base, usa los tres comandos que imprime el script en
una consola nueva y ciérrala al acabar. La ejecución con -Abrir desactiva la
sincronización de pedidos durante la prueba y restablece el entorno al salir.

Para probar el PR #33 antes de integrar las ramas, genera la base sin -Abrir en esta rama.
En otra copia del repositorio con la rama del PR #33 ejecuta los tres comandos impresos.
Los botones de boceto y --demo-mesas siguen usando datos de simulación en memoria.

## Comprobación manual

1. Entra como cajero1, abre caja con S/ 100 y registra un cliente ficticio.
2. Comprueba que hay 30 unidades de chaufa y cero de tallarín. Vende dos chaufas a S/ 18 y cobra S/ 36 en efectivo sin descuentos ni propinas.
3. Comprueba que quedan 28 unidades y que el efectivo esperado es S/ 136 sin otros movimientos. Cierra caja y vuelve a abrir la misma base para verificar persistencia.
4. En reportes filtra septiembre a noviembre de 2026. Hay 500 clientes iniciales, 4.000 ventas ficticias, 91 turnos cerrados y comprobantes DEMO-001. No corresponden a operaciones fiscales.

Las ventas históricas recrean el escenario de Cafetería en una base nueva con el esquema actual. No se lee el archivo anterior. No se crean pedidos QR ni registros MySQL.
