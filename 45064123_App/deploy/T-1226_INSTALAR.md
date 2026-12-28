# T-1226 · Instalar en producción (detenciones de cámara que no se cerraban)

Para Emiliano. Servidor de la app **2k22recimgProd (172.16.18.52)**; base **SQL Server** `PSAG_Mantenimiento` (PSAG-SQL 172.16.12.189).
Rama `agente-psag-conv/T-1226`, sale de **0e17af5 (lo que está en producción)**.

> Probado en SQLite y en SQL Server de TEST (`PSAG_Mantenimiento_TEST`): suite completa en verde. Las consultas
> `T-1226_consultas.sql` se corrieron en DEV y en TEST (sólo SELECT).

## 0. Qué cambia y qué NO

| Pieza | ¿Se reinstala? | Qué |
|---|---|---|
| **API** (`PSAG_Mantenimiento_API`) | **Sí** | La detención se cierra siempre que llega la parada cerrada (también con fin incierto, marcada como dudosa, y aunque el operario ya la haya declarado). Control nuevo en el job de turnos. **Segunda entrega (fin cierto)**: la cerrada que no llega al umbral igual cierra la detención que ya existía; la cerrada que llega después del corte de turno corrige la parte que contiene el fin (y deja en 0 las partes que no corresponden); al cerrar el turno, la detención cuya parada ya terminó se cierra con ese fin en vez de saltearse. |
| **Web** | Sí (recomendado) | En *Declarar detención*, aviso "Hora de la cámara dudosa" junto al botón "Usar la de la cámara". Sin la Web nueva, todo funciona igual (sólo no se ve el aviso; el historial sí lo dice). |
| **Servicio `PSAG_ConteoCamara`** | **No** | No cambia ni el servicio ni su `appsettings` (`C:\PSAG\ConteoCamara`). |
| **Base de datos** | **No** | Sin script SQL (no se usó el número 49). |

**Causa** (detalle en la entrega): cuando la parada terminaba con *fin incierto* (la cámara perdió, congeló o **re-ancló** el video
cerca del arranque: "salto en la hora de los cuadros" en el log del servicio) la API mandaba el arranque en `null` y la
detención quedaba "parada" hasta el fin del turno. Además, si el operario la declaraba mientras seguía parada, el cierre no se
aplicaba nunca.

**Segunda entrega (fin cierto, ~50 de las 74)**: el camino normal (la cerrada llega a tiempo) cierra bien también con el T1
abierto por el job (probado). Quedaban abiertas por tres caminos, reproducidos en tests (`CierreDetencionFinCiertoTests`):
(a) la parada quedó guardada en `CAM_Paradas` pero el paso de las detenciones de ese lote no la cerró, y al cerrar el turno
se la salteaba "porque ya terminó"; (b) la cerrada no llegó al umbral (umbral cambiado, o "hasta" de la en curso posterior al
fin) y la detención nacida de la en curso no se tocaba; (c) la cerrada llegó después de que el cambio de turno cortara la
detención: el arranque quedaba en el corte (13:00 → 447 min). Cuál fue en cada caso lo dice la consulta 6 (columna
`Diagnostico`); hasta tenerla son **hipótesis**.

**Datos viejos**: al instalar **no se toca nada de antes** (ver 2). Las 74 detenciones desde el 21/12 se tratan aparte, cuando
decidas (consultas del punto 4).

## 1. Publicar API + Web

```powershell
$app = "C:\PSAG_Converting\45064123_App"   # ajustar
cd $app
Stop-Service PSAG_Mantenimiento_API
.\deploy\02-Publicar-Aplicacion.ps1 -OutputPath "C:\PSAG\Mantenimiento"
# Como siempre, el 02 regenera Api\appsettings.Production.json: volver a poner lo propio del servidor
# (Calidad:ClaveIngesta, cadena de conexión, etc.).
Start-Service PSAG_Mantenimiento_API
```

`/health` → `Healthy`.

## 2. Configuración del control (opcional: los valores por defecto ya son seguros)

Viene en `Api\appsettings.json`. Para cambiarla, en `Api\appsettings.Production.json`:

```json
"ControlDetencionesCamara": {
  "Habilitado": true,
  "HorasAtras": 24,
  "Desde": null,
  "MinutosSinActualizar": 15
}
```

| Clave | Default | Qué hace |
|---|---|---|
| `Habilitado` | `true` | Lo corre el job de turnos, cada minuto. `false` lo apaga (el arreglo de la ingesta sigue). |
| `HorasAtras` | `24` | Sólo mira detenciones con hora de parada en las últimas 24 h. |
| `Desde` | `null` | Sólo **cierra** detenciones cuya parada cerrada **llegó** desde esta hora. `null` = desde que arrancó la API: **al instalar no toca nada de antes**. Para cerrar las viejas (sólo si lo decidís), poné por ejemplo `"2026-12-21T00:00:00-03:00"` **y** `HorasAtras` que las cubra (p. ej. `240`); después volvé a `null`. |
| `MinutosSinActualizar` | `15` | Una detención **en curso** (sin parada cerrada) con más de 15 min se **avisa en el log** si la cámara no manda datos hace más de 15 min o vio 15 min de marcha sin que llegue la parada cerrada. **No se cierra ni se inventa un fin.** |

Qué hace con cada detención de cámara sin arranque detectado:
- su parada ya está en `CAM_Paradas` con fin → la cierra con ese fin (igual que la ingesta), dudosa si `FinIncierto`, con
  una línea en el historial y en el log. Idempotente: una cerrada ya no vuelve a entrar.
- sigue en curso → sólo log (una vez por detención).

Además (sin configuración, siempre): al **cerrar un turno** (job a la hora, o al abrir el siguiente), una detención de
cámara pendiente de ese turno cuya parada ya terminó se cierra con el fin de la parada (log: `La detención DET-… seguía sin
arranque al cerrar el turno pero su parada … ya terminó: se cierra con ese fin`). Sólo toca el turno que se está cerrando:
al instalar no cambia nada de turnos ya cerrados.

## 3. Verificación

1. En el log de la API, al arrancar:
   `Control de detenciones de cámara abiertas (T-1226): paradas de las últimas 24 h que llegaron desde <hora de arranque>…`
2. La próxima parada de más de 5 min: al arrancar la máquina (60 s después) la detención muestra *Arranque detectado HH:mm*
   y la duración detectada deja de crecer (antes seguía hasta el fin del turno).
3. Si la cámara cerró con fin incierto: en el historial de la detención, "La cámara cerró la parada: arranque detectado a las
   HH:mm:ss (DUDOSO: …)" y, en *Declarar detención*, el aviso "Hora de la cámara dudosa".
4. Una detención declarada antes de que la máquina arranque: queda REGISTRADA con lo que declaró el operario; el historial
   dice "La detención ya estaba declarada: no cambia lo declarado".
5. Segunda entrega: si en el log aparece `arranque detectado corregido`, `no corresponde, queda en 0 min`, `terminó sin
   llegar al umbral pero ya tenía la detención` o `seguía sin arranque al cerrar el turno`, mandámelo con la hora: dice por
   cuál de los caminos (c), (b) o (a) iba a quedar abierta.
6. En el log, si el control tuvo que cerrar alguna: `Control de detenciones de cámara: DET-… seguía abierta y su parada … ya
   terminó a las …: se cerró con ese fin`. Si aparece seguido, avisame (quiere decir que la ingesta no la cerró).

## 4. Consultas de solo lectura (las 74)

```powershell
sqlcmd -S 172.16.12.189 -d PSAG_Mantenimiento -E -C -W -s ";" -i "$app\deploy\T-1226_consultas.sql" -o C:\Temp\T-1226_resultado.txt
```

Sólo SELECT. Mandame `T-1226_resultado.txt`. La columna `Diagnostico` separa `H1_FIN_INCIERTO`, `DECLARADA_ANTES_DEL_CIERRE`,
`SIN_PARADA_CON_ESE_ID` (H2 o en curso) y `OTRA`. Para las `H1_FIN_INCIERTO` sin segundos sin señal ni alertas, buscar en el
log del servicio ConteoCamara a esa hora: `salto en la hora de los cuadros; se descarta la ventana en curso`.

**Consulta 6 (fin cierto, segunda entrega)**: una fila por parte, incluidas las que SÍ tienen arranque detectado (cortadas
en el cambio de turno). `MinutosMostrados` = lo que se ve en pantalla. `Diagnostico`: `LLEGO_TARDE_DESPUES_DEL_CORTE` (c),
`CERRADA_BAJO_UMBRAL` (b), `PARADA_GUARDADA_SIN_CIERRE` (a) u `OTRA`. Para (a), buscar en el log de la API a la hora de
`LlegoLaCerrada`: `Lote de conteo por cámara rechazado`, `Error de negocio` (409 "Otro usuario modificó…") o
`Error no manejado`, y en el servidor del servicio la carpeta `pendientes\<cámara>\rechazados`.

## 5. Vuelta atrás

- Sólo apagar el control: `"ControlDetencionesCamara": { "Habilitado": false }` en `appsettings.Production.json` y reiniciar la API.
- Todo: volver a publicar API + Web desde 0e17af5 (lo de antes) y reiniciar. No hay script que deshacer.
- Lo que el arreglo ya escribió (arranque detectado, arranque corregido, partes en 0 y las líneas del historial) queda: es una sugerencia para el operario, no
  cambia lo declarado ni los minutos (pendiente = 0 efectivos). Insert-only: no se borra.
