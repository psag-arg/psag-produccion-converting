# T-1118 · Deploy en producción (alta de catálogos sin código)

Para Emiliano. Servidor de la app **2k22recimgProd (172.16.18.52)**; base **SQL Server** `PSAG_Mantenimiento` (PSAG-SQL 172.16.12.189).
Rama `agente-psag-conv/T-1118`.

> Probado en SQL Server de TEST (`PSAG_Mantenimiento_TEST`, armada con los scripts 02-08, 17, 18, 11, 12, 19-47) y en SQLite:
> suite de integración completa en verde.

## 0. Qué cambia

- **Sin scripts SQL.** No cambia el esquema ni los datos: sólo se publica la API (la Web no cambia).
- El alta de **Nueva línea** fallaba con 500 (`UQ_Lineas_Codigo`, clave duplicada `()`): el formulario no tiene campo Código y
  ya había una línea con código vacío (TANGO 2). Ahora, si el alta llega **sin código**, la API lo genera desde el nombre:
  MAYÚSCULAS, sin acentos, espacios colapsados ("FUTURA 3" → `FUTURA 3`). Si ya existe, `FUTURA 3-2`, `-3`…
- Vale para todos los catálogos con código: líneas, equipos, tipos y detalles de falla, turnos, productos, puntos de control y
  tipos de defecto de calidad, cámaras y grabadores (en calidad y cámaras, que no admiten espacios: `MANCHA-DE-TINTA`).
- Un código que **se escribe** y ya existe responde **409** "Ya existe una línea con el código X" (antes, 500).
- En la edición, dejar el código vacío conserva el que tenía.

## 1. Publicar la API

```powershell
$app = "C:\PSAG_Converting\45064123_App"   # ajustar
Stop-Service PSAG_Mantenimiento_API
cd $app
.\deploy\02-Publicar-Aplicacion.ps1 -OutputPath "C:\PSAG\Mantenimiento"
```

Como siempre, el 02 regenera `Api\appsettings.Production.json`: volver a poner lo propio del servidor.
`Start-Service PSAG_Mantenimiento_API` y `/health` → `Healthy`.

## 2. Probar

1. Como administrador, **Maestros → Líneas → Nueva línea**, con un nombre de prueba (p. ej. "PRUEBA T1118"): se guarda sin
   error. En la base: `SELECT LineaId, Codigo, Nombre FROM mnt.ABM_Lineas WHERE Nombre = N'PRUEBA T1118'` → `Codigo` = `PRUEBA T1118`.
2. Qué hacer con esa línea de prueba lo decide producción: **dejarla inactiva** (editarla y destildar Activa) o borrarla a mano
   en la base si no tiene nada asociado (la app no borra).
3. Opcional: otra alta con el mismo nombre da el código `…-2`.

## 3. TANGO 2 (independiente)

El workaround de producción (`UPDATE` de TANGO 2 a `Codigo = 'T2'`) es **independiente** de este deploy: se puede hacer antes,
después o no hacerlo. Esta versión no toca ese registro (editar TANGO 2 desde la app conserva su código, aunque sea vacío).

## Volver atrás

Publicar la versión anterior de la API. No hay nada que deshacer en la base (los códigos generados son datos normales).
