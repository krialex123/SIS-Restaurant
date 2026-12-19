-- MySQL 8.4. Aplicar después de 003. Ninguna caja recibe permisos implícitos.
ALTER TABLE AccesoPos
  ADD COLUMN VerPedidos BOOLEAN NOT NULL DEFAULT FALSE,
  ADD COLUMN DecidirPedidos BOOLEAN NOT NULL DEFAULT FALSE,
  ADD CONSTRAINT ck_permiso_pedidos CHECK (VerPedidos IN (0,1) AND DecidirPedidos IN (0,1)
    AND DecidirPedidos <= VerPedidos);

CREATE INDEX ix_pedidos_qr_sede ON Pedido (EmpresaId,SucursalId,Origen,CreadoUtc,Id);
