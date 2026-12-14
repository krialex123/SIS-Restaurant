"""Prueba aislada de persistencia en disco. Nunca abre el archivo real del POS."""
import sqlite3
import tempfile
from pathlib import Path
from contextlib import closing

def guardar(db, op):
    db.execute("INSERT INTO VentaPrueba VALUES (?)", (op,))
    db.execute("""INSERT INTO Outbox(OperacionId,EmpresaId,SucursalId,DispositivoId,Tipo,Contenido)
                  VALUES (?, 'empresa','local','caja','venta','{}')""", (op,))

with tempfile.TemporaryDirectory() as carpeta:
    ruta = Path(carpeta) / "prueba.db"
    with closing(sqlite3.connect(ruta)) as db:
        db.execute("CREATE TABLE VentaPrueba(Id TEXT PRIMARY KEY)")
        db.executescript(Path(__file__).with_name("001_cola.sql").read_text(encoding="utf-8"))
        guardar(db, "cancelada")
        db.rollback()
        guardar(db, "pendiente")
        db.commit()
    with closing(sqlite3.connect(ruta)) as db:
        assert db.execute("SELECT Id FROM VentaPrueba").fetchall() == [("pendiente",)]
        assert db.execute("SELECT OperacionId FROM Outbox WHERE ConfirmadaUtc IS NULL").fetchall() == [("pendiente",)]
        try:
            db.execute("INSERT INTO Outbox SELECT Secuencia+1, OperacionId, EmpresaId, SucursalId, DispositivoId, Tipo, Contenido, CreadaUtc, Intentos, ProximoEnvioUtc, ConfirmadaUtc, UltimoError FROM Outbox")
        except sqlite3.IntegrityError:
            db.rollback()
        else:
            raise AssertionError("Operación duplicada")
print("OK SQLite: reversión, reinicio y rechazo de operación duplicada")
