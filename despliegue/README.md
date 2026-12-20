# Carta pública por HTTPS

El paquete sirve la carta Blazor y la API pública con un único proceso Kestrel. La instancia privada usada por caja sigue separada y apunta a la misma base central. No exponer esa instancia ni MySQL al público. El flujo habitual de desarrollo y el modo simulado siguen disponibles.

## Preparar una versión

En Linux con SDK .NET 10, Bash y Python 3, desde la raíz del repositorio, sustituir el dominio de ejemplo por el origen externo exacto. Incluir el puerto si difiere de 443. Usar un directorio nuevo fuera del repositorio.

```bash
bash despliegue/publicar.sh /srv/sis/carta-v1 https://carta.example
```

El script publica la API y copia la web en wwwroot con Modo Api. No cambia la configuración original. El servidor necesita el runtime ASP.NET Core 10, un certificado válido para el dominio con cadena completa y su clave PEM fuera de wwwroot. Preparar MySQL según [datos](../datos/README.md) antes de arrancar.

## Iniciar

Configurar `ConnectionStrings__Central` en el gestor de secretos del servicio. Mantener claves de Data Protection persistentes y privadas para la cuenta del proceso. Usar una cuenta sin privilegios y proteger el acceso a los archivos de credenciales. Ejemplo con reenvío TCP de 443 a 8443 conservando TLS hasta Kestrel.

```bash
export Kestrel__Certificates__Default__Path=/etc/sis/fullchain.pem
export Kestrel__Certificates__Default__KeyPath=/etc/sis/privkey.pem
export SIS_ESCUCHA=0.0.0.0:8443
bash /srv/sis/carta-v1/iniciar.sh
```

Por defecto escucha solo en 127.0.0.1:8443. Publicar únicamente el puerto HTTPS previsto. Conservar la dirección IP de origen para que las cuotas se apliquen a cada red. Programar el reinicio tras renovar el certificado. Verificar `/health/live`, la carta, el QR de prueba y el seguimiento según la [guía de integración](../docs/arquitectura/integracion-carta-pedidos.md). Comprobar que `/api/v1/pos/eventos` responde 404. Para revertir, parar el proceso y arrancar la versión previa compatible con el esquema existente.

## Comprobar la concurrencia

Ejecutar `bash datos/verificar.sh` con Docker, OpenSSL, Python 3 y SDK .NET 10. Levanta MySQL efímero y ejecuta el paquete publicado en loopback con certificado temporal. El ensayo usa 20 comensales de una mesa y una IP. Cada uno valida el QR, consulta la carta, abre sesión, envía su pedido, repite la misma solicitud y recupera sus propios datos. Se mide el tiempo del primer POST de cada pedido, incluido TLS. Se comprueban los totales en MySQL.

Con las cuotas predeterminadas se comprueba además HTTP 429 en la apertura 61 y que Mis pedidos siga disponible. Es una ráfaga corta en CI, sin renderizado de navegador. Para dimensionar el local hay que medir también la red y el equipo reales.
