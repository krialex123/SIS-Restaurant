# Alcance funcional — propuesta v0.2

Estado: borrador para revisión del equipo. Resumen funcional de la propuesta de visión del producto; no define arquitectura ni contratación de proveedores.

## Propósito y base
Conservar y adaptar el POS de Cafetería (usuarios, catálogo, inventario, clientes, ventas, caja, reportes, respaldos y pruebas). El diferencial de SIS-Restaurant es conectar la experiencia móvil del comensal con el POS, sin duplicar catálogos ni perder consistencia de datos.

## Recorrido principal
1. El cliente escanea un QR, preferentemente individual por mesa (modelo por validar), y visualiza la carta sin instalar una app.
2. Consulta platos, categorías, fotografías, descripciones, precios y disponibilidad. Selecciona cantidades y observaciones.
3. Confirma el pedido; se asigna un número único y se registra la mesa antes de iniciar un cobro.
4. El pedido llega a caja independientemente del estado del pago.
5. El cliente elige pagar en línea mediante pasarela o pagar en caja. El pago online solo se confirma tras verificar el resultado con el proveedor.
6. Caja busca por mesa o número de pedido, consulta detalle, importe, saldo y estado, cobra los pendientes y finaliza la operación. Se conserva el registro de pedidos directamente desde POS.

## Operación y reglas
- Pedidos y pagos tienen estados independientes. Un pago rechazado o incierto no se convierte en confirmado; evitar cobro duplicado ante reintentos.
- Una mesa puede agrupar varios pedidos (propuesta). No permitir acceso no autorizado ni pedidos abusivos.
- Verificar precios y disponibilidad antes de confirmar. Conservar importes históricos.
- Relacionar pedidos con ventas, inventario y caja sin duplicar operaciones; distinguir pagos digitales de efectivo físico.
- Mantener trazabilidad, permisos, recuperación y auditoría; no almacenar números completos de tarjeta ni CVV.
- Evaluar cancelaciones, devolución, conciliación, comandas, cocina y división de cuentas.

## Pagos y comprobantes
Evaluar Izipay Online, Culqi, Niubiz, Mercado Pago u otros proveedores compatibles con pagos web. Comparar seguridad, comisiones, soporte, liquidación, devoluciones y ambientes de prueba. No hay proveedor elegido.
Se propone facturación electrónica desde el POS: boletas y facturas con el RUC del restaurante, consulta de estado, impresión o descarga y manejo de rechazo. Evaluar API de proveedor (NubeFact, Facturalo), Facturador SUNAT o emisión desde sistema propio. El estado tributario es independiente del pago; validar momento legal de emisión y demás reglas con el contador.

## Decisiones pendientes
QR por mesa, validación de consumo activo, pedido como invitado, cocina y comandas, división de cuentas, operación sin internet, datos compartidos y recuperación, arquitectura, multiestablecimiento, proveedores y viabilidad económica. IA y cámaras quedan fuera de la primera etapa. No publicar cotizaciones o información comercial reservada en este repositorio público.

## Revisión del equipo
Indicar módulo/requisito, observación, alternativa, beneficio, esfuerzo, riesgos, dependencias y evidencia. Después de la revisión se aprueban alcance, diseño, backlog, responsables y sprints.
Ver [mapa de módulos](modulos.md) y [backlog preliminar](product-backlog.md).
