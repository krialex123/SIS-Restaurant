# Pagos y comprobantes en Perú · Evaluación inicial para #4 y #5

Consulta del 14 de diciembre de 2026. Valores referenciales sujetos a vigencia, rubro y contrato.
Se mantiene el cobro en caja. No se contratan servicios durante esta fase.

## Pagos en línea

| Opción | Referencia publicada | Qué cotizar |
|---|---|---|
| [Izipay Online](https://www.izipay.pe/izipay-online/) | [Condiciones consultadas](https://cdnwebb.izipay.pe/content-manager/pdfs/terminos/230/T%C3%A9rminos%20y%20condiciones#page=24) con 3,44 % nacional o 4,09 % internacional más S/ 0,69 por transacción, antes de IGV | Vigencia para restaurante, cargo fijo, alta y plazo de abono |
| [CulqiOnline](https://ayuda.culqi.com/portal/es/kb/articles/cual-es-la-comision-de-culqionline) | 3,44 % nacional o Yape y 3,99 % internacional, más USD 0,20 | Tipo de cambio de liquidación, impuestos aplicables, contracargos y devoluciones |

Con una tarjeta nacional y un pedido de S/ 25, el componente porcentual es S/ 0,86.
Izipay daría S/ 1,55 antes de IGV con esa referencia. Culqi daría S/ 0,86 más USD 0,20
antes de ajustes. Comparar liquidaciones en la misma moneda y con impuestos antes de elegir.
El cargo fijo resulta especialmente relevante para pedidos pequeños.

Evaluar primero Izipay en pruebas y mantener Culqi como alternativa. Solicitar acceso de prueba,
condiciones del comercio y documentación de confirmación y reembolso. Usar la interfaz del proveedor
para capturar datos de tarjeta. El servidor debe autenticar la notificación según el proveedor,
verificar referencia, moneda, monto y estado y deduplicar el evento. No marcar pagado por la redirección
del navegador. Si hay un pago en revisión, consultar su estado antes de volver a cobrar en caja.

## Facturación electrónica

| Alternativa | Costo y dependencia | Validación previa |
|---|---|---|
| [NubeFact por API](https://www.nubefact.com/soluciones) | Cotizar API, alta, cuota, excedentes y soporte por RUC. El [precio de NubeFact Online](https://www.nubefact.com/landing-page/1000) no determina el costo de integración | Pedir ambiente de prueba, límites y acceso a XML, PDF y constancias |
| [SEE desde sistemas del contribuyente](https://cpe.sunat.gob.pe/certificado-digital) | Presupuestar desarrollo, firma, certificado si corresponde, almacenamiento y mantenimiento normativo | Confirmar modalidad y obligaciones aplicables al RUC con el contador, incluida la intervención de OSE cuando corresponda |

Priorizar una prueba con proveedor API para reducir desarrollo inicial. Comparar el costo anual con
la alternativa propia al conocer el volumen mensual de boletas, facturas y notas.
Separar venta, pago y estado fiscal. Guardar serie, correlativo y respuesta del emisor.
Tras un corte, consultar el comprobante previo antes de repetir el envío. Un ticket de prueba
no acredita emisión electrónica. Validar reglas de contingencia y plazos antes de operar.

Criterio de selección: verificar emisión, rechazo, consulta tras timeout y nota de crédito,
además del costo total y soporte. La elección queda pendiente de cotizaciones y pruebas.
