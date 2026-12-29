# T-1252 · Instalar en producción (minutos de cada parada en el gráfico de velocidad)

Para Emiliano. Servidor de la app **2k22recimgProd (172.16.18.52)**; base **SQL Server** `PSAG_Mantenimiento` (PSAG-SQL 172.16.12.189).
Rama `agente-psag-conv/T-1252`, sale de **1c2a3f0 (lo que está en producción: T-1143 + T-1226 + T-1216 + T-1251)**.

> Probado en SQLite y en SQL Server de TEST (`PSAG_Mantenimiento_TEST`): suite completa en verde.

## 0. Qué cambia y qué NO

| Pieza | ¿Se reinstala? | Qué |
|---|---|---|
| **API** (`PSAG_Mantenimiento_API`) | **Sí** | El tablero (`GET api/tablero/turno`) trae, en la velocidad, el umbral de detención de la cámara oficial de mangas y, en cada parada del gráfico, su duración, si llega al umbral y las detenciones del turno que se superponen. Campos nuevos: nada existente cambia. |
| **Web** | **Sí** | El gráfico de velocidad marca esas paradas, muestra los minutos y abre sus detenciones. |
| **Servicio `PSAG_ConteoCamara`** | **No** | No cambia. |
| **Base de datos** | **No** | Sin script SQL. |

Conviene instalar las dos juntas. Si quedara sólo una: API nueva + Web vieja = todo igual que hoy (la Web ignora los campos);
Web nueva + API vieja = el gráfico no marca ninguna parada (no rompe).

## 1. Qué se ve en pantalla

En **Tablero del turno** (operador) y **Tablero gerencial**, bloque **Velocidad** y su modal (*Ver detalle*):

1. Las paradas que duraron **al menos el mínimo para crear una detención** (hoy 5 min: el *Umbral de detención* de la cámara
   oficial de mangas en Maestros → Cámaras) tienen una **franja roja** con una raya abajo.
2. **Mouse**: al pasar por encima, un cartelito: "Parada 14:00–14:10 · 10 min" y la detención con sus minutos
   ("DET-…: 10 min a declarar" o "12 min" si ya está declarada). **Clic**: se abre el modal *Detenciones de la parada* con esas
   detenciones (como en *Totales*): el código abre el resumen y, si es pendiente y se puede, **Declarar**.
3. **Tablet**: el **primer toque** muestra el número en el gráfico; el **segundo toque** abre el modal.
4. **Sin detención registrada** (todavía no llegó, o la cámara no crea detenciones): dice los minutos de la parada y
   "sin detención registrada"; no abre nada.
5. Las paradas más cortas que el mínimo (microcortes) no se marcan.
6. Los minutos son **los de la detención** (los mismos que la lista de detenciones del tablero), no los del gráfico.

Quién declara desde ese modal: el operador en su turno; en el gerencial o por línea, quien hoy puede declarar
(supervisor/administrador con alta de detenciones). **Con el turno cerrado, sólo lectura.**

## 2. Publicar API + Web

```powershell
$app = "C:\PSAG_Converting\45064123_App"   # ajustar
cd $app
Stop-Service PSAG_Mantenimiento_API
.\deploy\02-Publicar-Aplicacion.ps1 -OutputPath "C:\PSAG\Mantenimiento"
# Como siempre, el 02 regenera Api\appsettings.Production.json: volver a poner lo propio del servidor.
Start-Service PSAG_Mantenimiento_API
```

`/health` → `Healthy`. En la tablet, recargar con Ctrl+F5 (o cerrar y abrir el navegador).

## 3. Cómo probarlo

1. Abrí el tablero de una línea con una parada de más de 5 min en el turno (o el gerencial de un turno de hoy).
2. Pasá el mouse por la franja roja: los minutos tienen que ser los mismos que esa detención en *Detenciones → Totales*.
3. Clic: se abre *Detenciones de la parada* con esa detención. Si está pendiente y es tu turno, aparece *Declarar*.
4. En el gerencial, elegí un turno **cerrado**: el modal abre igual, sin *Declarar* ("el turno está cerrado").
5. (Opcional) En Maestros → Cámaras cambiá el umbral de la cámara oficial de mangas (p. ej. 3 min): al recargar el tablero se
   marcan también las paradas de 3–5 min. Volvé el valor como estaba.

## 4. Vuelta atrás

Reinstalar el paquete anterior (1c2a3f0) de API y Web con el mismo `02-Publicar-Aplicacion.ps1`. No hay datos ni esquema que
deshacer.
