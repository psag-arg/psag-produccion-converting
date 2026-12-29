# T-1253 · Instalar en producción (detenciones mirando solo el rodillo + tope de velocidad del gráfico + cartel de cámara sin video)

Para Emiliano. Servidor de la app **2k22recimgProd (172.16.18.52)**; base **SQL Server** `PSAG_Mantenimiento` (PSAG-SQL 172.16.12.189).
Rama `agente-psag-conv/T-1253`, sale de **9237bed** (main: producción + T-1216 + T-1251 + T-1252). Si T-1252 todavía no está
instalado, este paquete lo incluye (T-1252 no tiene SQL).

> Probado en SQLite y en SQL Server de TEST (`PSAG_Mantenimiento_TEST`): suite completa en verde.

## 0. Qué cambia y qué NO

| Pieza | ¿Se reinstala? | Qué |
|---|---|---|
| **Base de datos** | **Sí: script 50** (antes de la API) | `ABM_Lineas.DetencionSoloRodilloDesde`, `CAM_Paradas.NoCuentaSoloRodillo` y `ABM_Lineas.VelocidadMaximaMetrosMinuto` (con su CHECK), todas NULL. No cambia ningún dato. |
| **API** (`PSAG_Mantenimiento_API`) | **Sí** | La regla del rodillo (ingesta, tablero, indicadores, Presupuesto vs. real, Excel/PDF, registro de paradas, gráfico). Tope de velocidad del gráfico (sección 1b). Cierre de la alerta "pérdida de conexión" cuando vuelve el video (sección 1c). `appsettings.json`: secciones nuevas `Tablero` y `AlertasCamara` (no hace falta tocarlas). |
| **Web** | **Sí** | Maestros → Líneas: tilde, ayuda y aviso, y la velocidad máxima. Registro de paradas: "No cuenta (rodillo girando)". Gráfico de velocidad: minuto parcial y eje. Cartel de cámara con fecha si el corte no es de hoy. |
| **Servicio `PSAG_ConteoCamara`** | **No** | No cambia: sigue mandando todas las paradas con su tipo (PARADA / SIN_MANGAS). |

**Corte**: sólo la API (y la Web), el rato de publicar: unos minutos. **El conteo NO se corta**: el servicio de cámaras sigue andando y
guarda sus lotes en `pendientes\`; cuando vuelve la API los reenvía (la ingesta es idempotente). Las detenciones automáticas de
ese rato se crean al llegar el reenvío.

## 1. La regla

Tilde por línea **"Detenciones: mirar solo el rodillo"** (Maestros → Líneas → editar):

- **SÍ**: con el rodillo girando **no hay detención ni microcorte**, dure lo que dure y aunque no pasen mangas (paradas
  "sin mangas" de la cámara). Con el rodillo **parado** (PARADA) hay detención y el umbral de la cámara (Maestros → Cámaras,
  hoy 5 min) decide si es detención o microcorte.
- **NO**: como hasta hoy (PARADA y "sin mangas" cuentan igual).
- Rige **desde que se guarda el tilde**: lo registrado antes (paradas y detenciones) se ve igual que antes. Cada parada guarda al
  llegar si contó o no: destildar después no hace contar las que no contaron, y tildar no borra lo que ya contó.
- Una parada "sin mangas" que sigue y en la que después **se para el rodillo** pasa a PARADA: ahí se crea la detención, con la
  hora en que dejaron de salir mangas (la cámara no informa a qué hora se paró el rodillo).
- Todas las paradas siguen en *Paradas y producción (cámara)*; las que no cuentan dicen **"No cuenta (rodillo girando)"**.
- La **velocidad** del gráfico no cambia: esos minutos sin mangas siguen en 0; sólo no se marcan como parada que llega al umbral.

## 1b. Tope de velocidad del gráfico (T-1251 ajuste)

Caso: Tango 2, 29/12 09:29, el gráfico mostraba 1.044 m/min: un minuto con 12 s de marcha y 6,8 mangas justo antes de una
parada (con minutos completos el máximo del turno fue 697). Ahora, en **todas las líneas**:

1. Un minuto con **menos de 30 s de marcha** no se dibuja como velocidad: la línea lo salta (sin cortarse: no es falta de datos)
   y queda un **punto gris** abajo; al pasar el mouse: "minuto parcial: 12 s de marcha (6,8 mangas)". Los 30 s se cambian en
   `appsettings` de la API: `"Tablero": { "SegundosMinimosMinutoVelocidad": 30 }` (1 a 60).
2. **Ningún punto pasa la velocidad máxima de la línea** (Maestros → Líneas, *Velocidad máxima de la máquina*; vacío = **700
   m/min**). El eje llega como mucho a máximo × 1,1 redondeado a 50 (700 → 800). La raya de la velocidad esperada sigue igual.
3. **"Ahora"**: si el último minuto es parcial, muestra el último minuto válido (si fue una parada, 0).
4. **Promedio del turno**: el cálculo NO cambia (ya pondera por segundos de marcha); en el tablero sólo se topea a la máxima si
   la pasara. **Presupuesto vs. real**, Excel y PDF: sin cambios.
5. Mangas, segundos de marcha y minutos guardados **no se modifican**: es sólo lo que se muestra.

El script 50 **no carga** velocidades: todas las líneas quedan vacías (= 700). Si alguna máquina da otra velocidad, cargarla en
Maestros → Líneas.

## 1c. Cartel "pérdida de conexión de cámara" que no se iba (T-1253 alertas)

Caso: Tango 1, **T1-CAM28**: el tablero del 29/12 decía "pérdida de conexión desde las 12:30" con la cámara en vivo. Era la alerta
SIN_VIDEO del **24/12 12:30:57**, que seguía abierta. **Causa**: la alerta la abre y la cierra el servicio de cámaras, que se acuerda
de ella sólo en memoria; si el servicio (o esa cámara) se reinicia con la alerta abierta, nunca manda el cierre. Puede pasar con
cualquier cámara (también si el lote del cierre queda en `pendientes\rechazados` o si se cambia el código de la cámara).

Arreglo, sólo en la API (el servicio no cambia), para todas las líneas:

1. Cuando llegan **2 minutos seguidos con video** posteriores al inicio de una SIN_VIDEO abierta, la API la cierra con **fin = el
   primero de esos minutos** (cuando volvió el video, no la hora de instalar). Un minuto suelto con video no la cierra.
2. El cartel sigue 2 minutos después del cierre y junta cortes seguidos en uno solo: no parpadea si el video está inestable.
3. El cartel dice "desde las 12:30" si es de hoy y **"desde el 24/12 12:30"** si no.
4. **La alerta vieja del 24/12 se cierra sola** con el primer lote con video que llegue después de instalar: la API mira los minutos
   guardados desde el 24/12 12:30:57 y le pone de fin el primer minuto con video (debería ser el 24/12 a los pocos minutos). **No
   hay que cerrarla a mano** ni correr nada aparte. Se mira hasta 31 días hacia atrás, una sola vez (cerrada, no se vuelve a mirar).

## 2. Pasos

1. **Respaldo** de la base `PSAG_Mantenimiento` (como siempre antes de un script):
   ```powershell
   $f = Get-Date -Format yyyyMMdd_HHmm
   sqlcmd -S 172.16.12.189 -E -b -Q "BACKUP DATABASE [PSAG_Mantenimiento] TO DISK = N'C:\Backups\PSAG_Mantenimiento_antes_T1253_$f.bak' WITH INIT, CHECKSUM, COPY_ONLY, STATS = 10"
   ```
2. Parar la API: `Stop-Service PSAG_Mantenimiento_API` (el servicio de cámaras **no** se para).
3. **Script 50** (desde el repo, en el servidor o en una PC con acceso al 189):
   ```powershell
   sqlcmd -S 172.16.12.189 -d PSAG_Mantenimiento -E -C -I -b -f 65001 -i database\50_t1253_detencion_solo_rodillo.sql
   ```
   Tiene que decir "Columna ABM_Lineas.DetencionSoloRodilloDesde agregada", "Columna CAM_Paradas.NoCuentaSoloRodillo agregada",
   "Columna ABM_Lineas.VelocidadMaximaMetrosMinuto agregada" y "CHECK CK_ABM_Lineas_VelocidadMaxima creado".
   (El 49 es de la T-1217, otra rama: no hace falta para el 50.)
4. Publicar API + Web:
   ```powershell
   $app = "C:\PSAG_Converting\45064123_App"   # ajustar
   cd $app
   .\deploy\02-Publicar-Aplicacion.ps1 -OutputPath "C:\PSAG\Mantenimiento"
   # Como siempre, el 02 regenera Api\appsettings.Production.json: volver a poner lo propio del servidor.
   Start-Service PSAG_Mantenimiento_API
   ```
   `/health` → `Healthy`. En las tablets, Ctrl+F5.
5. **Maestros → Líneas**: editar **Tango 1** y **Tango 2**, tildar *Detenciones: mirar solo el rodillo*, Guardar.
   **Tango 3 queda en NO** (no tiene el dato del rodillo). Si al tildar aparece un aviso amarillo ("la cámara … no mira el
   rodillo"), la cámara que detecta paradas de esa línea no tiene el rodillo en la calibración: no se tilda (o se revisa la
   calibración en Maestros → Cámaras).

## 3. Cómo probarlo

1. Maestros → Líneas: Tango 1 y 2 en "Sí" (al pasar el mouse dice desde cuándo); Tango 3 en "No".
2. Después de una parada "sin mangas" con el rodillo girando (p. ej. falta de mangas en la mesa), en *Paradas y producción
   (cámara)* aparece con "No cuenta (rodillo girando)"; en el tablero no suma a microcortes ni crea detención.
3. Una parada con la máquina parada (rodillo quieto) de más de 5 min sigue creando la detención pendiente, como siempre.
4. Lo de antes del tilde (p. ej. el tablero de ayer) se ve igual que antes de instalar.

5. Velocidad: en el tablero de un turno con una parada, el minuto justo antes de parar (si tuvo menos de 30 s de marcha) aparece
   como punto gris abajo y la línea no pega un salto; nada pasa 700 y el eje termina en 800.

6. Cámara: unos minutos después de instalar, el tablero de Tango 1 ya no muestra "pérdida de conexión". En *Paradas y producción
   (cámara)* (alertas de los últimos días) la del 24/12 aparece cerrada, con el detalle "Cerrada por la API: volvió el video…".
   Consulta opcional: `SELECT Codigo = c.Codigo, a.Tipo, a.FechaHoraInicio, a.FechaHoraFin, a.Detalle FROM mnt.CAM_Alertas a
   JOIN mnt.CAM_Camaras c ON c.CamaraId = a.CamaraId WHERE a.FechaHoraFin IS NULL` (sólo debería listar cortes reales en curso).

## 4. Vuelta atrás

1. Respaldo (o el del paso 2.1).
2. `Stop-Service PSAG_Mantenimiento_API`.
3. Reinstalar la API y la Web anteriores con `02-Publicar-Aplicacion.ps1`.
4. Si se quiere sacar también el esquema: `database\50_t1253_detencion_solo_rodillo_rollback.sql` (lista antes qué líneas
   tenían el tilde, cuántas paradas no contaban y las velocidades máximas cargadas; esas vuelven a contar como microcortes con la API anterior; las detenciones
   que no se crearon no aparecen). La API anterior anda igual con las columnas puestas: el rollback del 50 es opcional.
5. `Start-Service PSAG_Mantenimiento_API`.
