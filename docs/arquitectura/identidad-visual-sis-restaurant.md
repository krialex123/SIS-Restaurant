# Propuesta de Identidad Visual — SIS-Restaurant (Fase 1)

- **Estado:** Propuesta para evaluación del equipo (previa a un rediseño global).
- **Rama / PR:** `feature/fase-01-pos-ui` / PR #33.
- **Alcance:** Identidad comercial multi-sucursal (chifa, pollería, cevichería, restobar), sin modificar API, MySQL ni flujo SQLite (`RUTA_DB`).

## 1. Diagnóstico de herencia (cafetería -> restaurante)
- Se conserva paleta rojiza heredada (`#991B1B` / `#FEE2E2`) y convenciones de cafetería que reducen la neutralidad comercial.
- El rojo como color dominante compite con alertas críticas (errores, anulaciones, bloqueos).

## 2. Alternativas al rojo dominante y paleta propuesta
| Opción | Primario | Acento / Soporte | Ventaja comercial | Riesgo / Nota |
| :--- | :--- | :--- | :--- | :--- |
| **A. Slate + Teal (Recomendada)** | `#0F766E` | `#0F172A` / `#B45309` | Sobria, moderna, adaptable a cualquier carta | Requiere revisar contraste en badges heredados |
| **B. Grafito + Ámbar** | `#1E293B` | `#D97706` | Estética editorial/gastronómica | Menos diferenciación si hay mucho texto gris |
| **C. Marino + Esmeralda** | `#1D4ED8` | `#047857` | Alta legibilidad en salones iluminados | Puede sentirse más corporativa que gastronómica |

### Tokens base (Opción A — Recomendada)
- **Fondo general:** `#F8FAFC`
- **Superficie / Tarjetas:** `#FFFFFF` (borde `#E2E8F0`)
- **Texto principal / Secundario:** `#0F172A` / `#475569`
- **Acción primaria:** `#0F766E` (hover `#115E59`, texto `#FFFFFF`)
- **Acción secundaria:** `#FFFFFF` con borde `#CBD5E1` y texto `#0F172A`
- **Semánticos:** Éxito `#15803D`, Advertencia/Pendiente `#B45309`, Error/Bloqueo `#B91C1C`

## 3. Sistema de componentes y jerarquía
- **Tipografía:** `Segoe UI` (escala: título `18-20px` SemiBold, subtítulo `14px` SemiBold, cuerpo `13px` Regular, tabular en montos).
- **Bordes y radios:** `CornerRadius="8"` en tarjetas y botones; `CornerRadius="6"` en inputs/chips.
- **Iconografía:** trazo uniforme, sin emojis mezclados en controles críticos ni referencias a cafetería.
- **Espaciado:** grilla base de `8px` (`8`, `16`, `24`); máximo 1 CTA primario por bloque.

## 4. Ergonomía táctil y resoluciones
- **Pantallas táctiles:** alto mínimo de `44-48px` en botones operativos, separación `>= 8px` entre acciones destructivas y de confirmación.
- **Resoluciones:**
  - `1366x768`: priorizar 1 panel principal + cajón/modal contextual; evitar tablas con >6 columnas visibles.
  - `1920x1080+`: habilitar vistas maestras/detalle y bandeja lateral de pedidos sin encoger tipografías.

## 5. Limpieza de referencias de cafetería
- Sustituir textos, subtítulos, logos temporales y comentarios heredados por marca neutra (`SIS-Restaurant` + nombre/tema de sucursal configurable en Fase 2).

## 6. Evidencia de inicio de sesión
- Adjuntar en el PR #33 la captura actualizada del login (`docs/evidencias/fase-01/despues/nuevo_login.png` o verificar el archivo exacto listado arriba).