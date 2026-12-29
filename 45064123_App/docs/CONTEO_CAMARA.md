# Conteo de producción y paradas por cámara (T-610)

Cuenta los rollos que salen de la cortadora de la **Tango 2 / Futura 2** y detecta las paradas mirando la
**cámara 09** del grabador Hikvision (NVR `172.16.9.67`). No requiere hardware nuevo ni toca el NVR: sólo lee el
video en vivo (una conexión RTSP de lectura).

Desde el 03/11/2026 el servicio corre **varias cámaras** (`ConteoCamara:Camaras`). La **cámara 09** sigue igual: sólo
informa, y las paradas detectadas se cruzan con las detenciones cargadas en *Calidad → Paradas y producción (cámara)*.
La **cámara 10** (rebobinadora) cuenta las **mangas** y **crea sola la detención** cuando la máquina queda parada 5
minutos o más (umbral configurable en Maestros). Ver la sección 8.

## 1. Cómo funciona

```
NVR 172.16.9.67 ──RTSP (canal 901, H.265 2560x1920 20 fps)──> ffmpeg.exe (proceso hijo)
      gris 640x480, 10 fps por stdout
                                   │
PSAG.Mantenimiento.ConteoCamara (servicio NSSM "PSAG_ConteoCamara")
   brillo medio de un cuadrado de 32 px por carril (zonas-camara.json)
   ventana de 10 s → espectro → frecuencia de corte común → estado por carril
   minutos por carril + paradas con histéresis
   lotes cada 30 s → carpeta pendientes\ → POST api/conteo-camara/ingesta (X-Clave-Ingesta)
                                   │
API (PSAG_Mantenimiento_API) → mnt.CAM_ConteosMinuto, mnt.CAM_Paradas (scripts 25 y 36; ex ConteosCamaraMinuto / ParadasCamara)
```

**Método** (validado en la prueba de factibilidad, informe `T-610_pruebas_camara_cortadora.md`): cada rollo que pasa
por el punto de un carril genera un ciclo de brillo. En cada ventana de 10 s se calcula el espectro de cada carril y
se busca la frecuencia común (la cortadora corta los 4 carriles a la vez, ~2,78 rollos/s = 167/min por carril).

| Estado del carril en la ventana | Regla | Rollos |
|---|---|---|
| `MARCHA` | se mueve (desvío del brillo > 8) y tiene pico en la frecuencia común, ≥ 80 % de la nominal | frecuencia × 10 s |
| `ACUMULACION` | se mueve pero sin la frecuencia de corte (pegados, a los tirones), o a menos del 80 % de la nominal | 0, o frecuencia × 10 s si el paso es regular pero lento |
| `PARADA` | el brillo no cambia | 0 |
| `SIN_SENAL` | no hubo video | 0 |

**Paradas** (histéresis): la línea está *en marcha* si los 4 carriles están en marcha y *detenida* si no. Para cambiar
hacen falta **2 ventanas seguidas** (20 s); el cambio se fecha al inicio de la primera, así no se corre la hora. Una
ventana suelta de un carril ruidoso no abre una parada y un arranque de 10 s no la corta. Tipo `PARADA` si en algún
momento estuvieron quietos los 4 carriles; `ACUMULACION` si no. `Carriles` = los que no estuvieron en marcha.
`InicioIncierto` / `FinIncierto`: el servicio arrancó con la línea parada o se cortó el video en medio de la parada.

**Cruce con detenciones** (se calcula al consultar): `CON_DETENCION` si hay una detención de la misma línea con
horario que se superpone (±5 min); `POSIBLE` si hay una sin horario del mismo día y turno; `SIN_DETENCION` si no.

## 2. Decisión de diseño: .NET + ffmpeg portable (no Python)

| | .NET 9 en el repo (elegida) | Python empaquetado |
|---|---|---|
| Runtime en el servidor | ya está (lo usa la API) | intérprete embebido + venv/wheels (numpy, opencv) |
| Paquetes | ninguno (framework compartido de ASP.NET Core) | ~150 MB de wheels a mano, sin pip online |
| Decodificación | `ffmpeg.exe` estático, un archivo | ídem |
| Servicio | NSSM, igual que la API | NSSM |
| Base de datos | por la API (Clean Architecture, EF Core, mismas reglas) | habría que duplicar validaciones y conexión |
| Mantenimiento | un solo stack, tests en `dotnet test` | dos stacks |

El cálculo es chico (DFT de 100 muestras × 4 carriles cada 10 s): no hace falta numpy ni OpenCV.

## 3. Archivos y configuración

Carpeta del servicio en el servidor: `C:\PSAG\ConteoCamara\`

| Archivo | Qué es | ¿Versionado? |
|---|---|---|
| `PSAG.Mantenimiento.ConteoCamara.exe` + dlls | el servicio | se publica |
| `ffmpeg\ffmpeg.exe` | ffmpeg estático con HEVC (usado en la prueba: 7.1 *essentials* de gyan.dev) | **no** (va en el paquete) |
| `appsettings.json` | parámetros (sección `ConteoCamara`) | sí, sin secretos |
| `zonas-camara.json` | coordenadas de los carriles | sí (valores calibrados); el instalador conserva el del servidor |
| `appsettings.local.json` | overrides del servidor (opcional) | no |
| `pendientes\lote-*.json` | lotes que la API todavía no aceptó | no |
| `pendientes\rechazados\` | lotes que la API rechazó 3 veces por su contenido (4xx), apartados para no trabar la cola | no |
| `pendientes\minuto-en-curso.json` | minuto incompleto al detener el servicio; se suma si se reinicia dentro de ese minuto | no |
| `logs\conteo.log` | salida del servicio (NSSM, rota a 10 MB) | no |
| `C:\PSAG\secretos\nvr.env` | `NVR=172.16.9.67`, `NVR_USER=...`, `NVR_PASS=...` | **nunca** |

**Secretos**: las credenciales del NVR se leen del `.env` (ruta en `ConteoCamara:Fuente:ArchivoCredenciales`), nunca se
loguean (el stderr de ffmpeg se filtra). La clave de ingesta es la misma que `Calidad:ClaveIngesta` de la API y va como
variable de entorno del servicio (`ConteoCamara__Api__ClaveIngesta`, la carga el instalador en NSSM).
Nota: la URL RTSP con usuario y clave queda en la línea de comandos del proceso ffmpeg (visible para administradores
del servidor). Conviene un usuario del NVR **sólo de lectura/visualización** para este servicio.

Parámetros principales (`appsettings.json` → `ConteoCamara`):

| Clave | Valor | Para qué |
|---|---|---|
| `Camara` | `T2-CAM09` | código de la cámara (Maestros → Cámaras) que define la línea. T-798 etapa 4: antes `PuntoControl` (se sigue leyendo) |
| `Fuente:RutaRtsp` | `/Streaming/Channels/901` | canal 09 en vivo |
| `Fuente:Canal` | (vacío) | T-785: número de cámara del grabador; si está, la ruta es `/Streaming/Channels/{Canal}01` y manda sobre `RutaRtsp` |
| `Fuente:AnchoDecodificado` × `AltoDecodificado` @ `Fps` | 640 × 480 @ 10 | lo justo para el método |
| `Analisis:FrecuenciaNominalHz` | 2.78 | velocidad normal; cambiarla si cambia el formato/velocidad |
| `Analisis:VentanasParaConfirmar` | 2 | histéresis (20 s) |
| `Analisis:SegundosMinimosParada` | 20 | cámara 09: paradas más cortas no se informan (quedan en los minutos). La 10 no lo usa (T-784) |
| `Api:UrlBase` | `http://localhost:5188` | la API en el mismo servidor |

## 4. Instalación offline en el servidor de Producción (2k22recimgProd, 172.16.18.52)

Requisitos que ya cumple el servidor: Windows Server 2022, runtime .NET 9 (hosting bundle de la API), NSSM en
`C:\PSAG\Mantenimiento\tools\nssm.exe`. Uso medido: ~0,3 núcleos y ~110 MB de RAM.
El servidor tiene que llegar al NVR `172.16.9.67:554` (RTSP/TCP). Verificar antes:
`Test-NetConnection 172.16.9.67 -Port 554`.

**En la PC de desarrollo**

1. `.\deploy\Empaquetar-ConteoCamara.ps1 -Ffmpeg <ruta a ffmpeg.exe estático con HEVC>` → `publish\ConteoCamara-AAAAMMDD.zip`.
2. Copiar el ZIP al servidor (carpeta compartida o USB). El paquete no lleva credenciales.

**En el servidor (PowerShell como Administrador)**

1. Base: correr `database\25_t610_conteo_camara.sql` (requiere el 23). `sqlcmd -S localhost\SQLEXPRESS -I -b -f 65001 -i 25_t610_conteo_camara.sql`.
2. API: publicar la versión de esta rama (`02-Publicar-Aplicacion.ps1`) y reiniciar `PSAG_Mantenimiento_API` y IIS.
   Si todavía no tiene `Calidad__ClaveIngesta`, configurarla (ver `docs/CALIDAD.md`).
3. Web → Maestros → Cámaras: dar de alta **`T2-CAM09`** en la línea Tango 2 y dejarla **Habilitada** (T-798 etapa 4; ver la sección 11).
4. Crear `C:\PSAG\secretos\nvr.env` con las tres líneas `NVR=172.16.9.67`, `NVR_USER=...`, `NVR_PASS=...`.
5. Descomprimir el ZIP en una carpeta temporal y, desde ahí: `.\06-Instalar-ConteoCamara.ps1`
   - copia a `C:\PSAG\ConteoCamara` (conserva `zonas-camara.json` y `appsettings.local.json` si ya existían),
   - restringe `C:\PSAG\secretos` a Administradores y SYSTEM,
   - pide la clave de ingesta (no se muestra) y registra `PSAG_ConteoCamara` con NSSM (inicio automático, reinicio ante fallas, logs rotados).
6. Verificar: `Get-Content C:\PSAG\ConteoCamara\logs\conteo.log -Tail 20` → "Video recibido del NVR"; a los 2 minutos,
   la pantalla *Paradas y producción (cámara)* muestra la hora en curso.

Actualizar: mismo paquete nuevo y `.\06-Instalar-ConteoCamara.ps1 -SoloActualizar`.
Detener: `C:\PSAG\Mantenimiento\tools\nssm.exe stop PSAG_ConteoCamara` (cierra prolijo y manda lo pendiente).

Probar sin instalar (desde la carpeta del servicio):

```powershell
.\PSAG.Mantenimiento.ConteoCamara.exe vivo --segundos 120          # en vivo, imprime cada ventana, no manda nada
.\PSAG.Mantenimiento.ConteoCamara.exe procesar --archivo c09.mp4 --inicio 2026-10-28T10:15:00-03:00 --eco
```

## 5. Recalibrar las zonas (si se mueve la cámara)

1. Foto a resolución completa: `.\PSAG.Mantenimiento.ConteoCamara.exe foto --salida C:\temp\cam09.jpg`
2. `.\PSAG.Mantenimiento.ConteoCamara.exe calibrar --foto C:\temp\cam09.jpg` → abre `C:\temp\calibracion.html` en el
   navegador del servidor (funciona sin internet), elegí el carril, hacé clic sobre el centro del carril en el tramo
   recto de salida, descargá `zonas-camara.json` y reemplazá el de `C:\PSAG\ConteoCamara`. Reiniciar el servicio.
3. Opcional, ajuste fino numérico: `.\PSAG.Mantenimiento.ConteoCamara.exe sugerir --segundos 300` (con la línea en
   marcha). Prueba puntos alrededor de cada zona y muestra los que tienen la señal más limpia **y siguen siendo del
   mismo carril** (columna *pertenencia*: la parte irregular de la señal se parece a la del punto actual del carril).
   Cambiar sólo si el puntaje mejora claro y la amplitud queda por encima de ~12.

Las fotos y videos quedan en el servidor: no se mandan a ningún servicio externo.

## 6. Contrato de ingesta

`POST api/conteo-camara/ingesta`, header `X-Clave-Ingesta`, JSON:

```json
{
  "camara": "T2-CAM09",
  "minutos": [
    { "minuto": "2026-10-30T08:16:00-03:00", "carril": 1, "cantidad": 166.7, "segundosMarcha": 60,
      "segundosParada": 0, "segundosAcumulacion": 0, "segundosSinSenal": 0, "estado": "MARCHA" }
  ],
  "paradas": [
    { "identificadorExterno": "T2-CAM09-20261030T105334Z", "inicio": "2026-10-30T07:53:34-03:00",
      "fin": "2026-10-30T07:54:54-03:00", "tipo": "PARADA", "carriles": [1,2,3,4],
      "inicioIncierto": false, "finIncierto": false }
  ]
}
```

- Todo o nada: si un elemento es inválido el lote entero vuelve 400. El servicio sigue con los lotes siguientes y, después de 3 rechazos, lo aparta a `pendientes\rechazados\` (sólo si en ese ciclo la API aceptó otro lote). Si todos vuelven con el mismo motivo (por ejemplo, falta el punto de control en Maestros) es configuración: corta y no aparta nada. 5xx, red y timeout se reintentan en orden.
- Idempotente: minuto+carril por punto y `identificadorExterno` de la parada. Respuesta 200 con nuevos y repetidos.
- Los segundos de cada minuto suman 60; minutos con segundos en cero; fechas no futuras (tolerancia 10 min).
- 401 sin clave o clave incorrecta, 503 si la API no tiene `Calidad:ClaveIngesta`.

Consultas (con sesión): `GET api/conteo-camara/paradas?fechaDesde&fechaHasta&lineaId&soloSinDetencion&segundosMinimos`
y `GET api/conteo-camara/produccion?fecha&lineaId`.

## 7. Limitaciones conocidas

- **Validar contra el contador de la cortadora** antes de usar los rollos como dato oficial (el método mide frecuencia,
  no cuenta objetos: con paso regular es exacto, en acumulación es aproximado).
- En **acumulación** (curva llena, rollos a los tirones) la frecuencia es ambigua: esas ventanas se marcan
  `ACUMULACION` y el conteo de esos minutos es aproximado (en la prueba del 25/10, ±7 % entre métodos).
- Cámara 09: resolución de 10 s; paradas de menos de 20 s no se informan como parada (sí quedan en los segundos de cada
  minuto). La cámara 10, con el detector por defecto (`VENTANAS`), tampoco informa paradas de menos de 20 s y junta
  microparadas con arranques de menos de 60 s (regla A); con `MANGAS` (T-784, sección 8.1.2) las detecta cuadro a cuadro
  y no descarta ninguna.
- Si cambia la velocidad nominal (otro formato) ajustar `FrecuenciaNominalHz`; si no, las ventanas lentas se ven como acumulación.
- Si se apaga el servicio de golpe (no por NSSM) se pierden hasta ~30 s de datos en memoria; un minuto partido por un
  reinicio queda con lo del primer envío (el segundo se toma como repetido).

## 8. Cámara 10: mangas, rodillo y detención automática (03/11/2026)

### 8.1 Método `MANGAS`

Medido en grabaciones reales del 02 y 03/11 (día y noche), decodificando el stream principal a 320x180 y 5 fps. Se
usa el **movimiento medio** de una zona (diferencia absoluta entre dos cuadros seguidos):

| Zona (px de 2560x1440) | En marcha | Parada |
|---|---|---|
| **Mesa** `X 1120 Y 160 960x560`: cruzan las mangas | un pulso de 15-45 por manga, una cada ~2,7 s; 0-2 entre mangas | 0-1 |
| **Rodillo** `X 240 Y 80 320x480` (arriba a la izquierda) | ~20 constante | 0-1 con el rodillo quieto |

Cada ventana de 10 s queda en:

| Estado | Regla |
|---|---|
| `PARADA` | el rodillo estuvo quieto (< 6) en más del 10 % de los cuadros (regla E, ver 8.1.1) |
| `ACUMULACION` → tipo de parada **`SIN_MANGAS`** | el rodillo gira pero no pasó ninguna manga en la ventana |
| `MARCHA` | el rodillo giró en al menos el 90 % de la ventana y pasó al menos una manga |

Las **mangas** se cuentan con histéresis 15/4 y 2,0 s mínimo entre mangas (desde T-1217 el producto que corre puede pisar
ese mínimo: sección 14) y van a `mnt.CAM_ConteosMinuto` (columna
`Cantidad`, ex `Rollos`) en el carril 1; la API las cuelga del turno de producción y la producción oficial sale de los
indicadores (T-798, sección 11).

**Detector de paradas (T-804)**: la cámara de mangas tiene dos, elegibles por cámara con `Mangas:DetectorParadas`:

| Valor | Detector | Estado |
|---|---|---|
| `VENTANAS` (**default**) | `DetectorParadas`: histéresis de ventanas de 10 s, con las reglas A, E y F (8.1.1) | **productivo** desde el 19/11, validado con video del 13 y 14/11 |
| `MANGAS` | `DetectorParadasMangas`: cuadro a cuadro por mangas y rodillo (T-784, 8.1.2) | en el código, **activable para probar** |

Sin el parámetro (o con un `appsettings.local.json` del servidor que no lo trae) queda `VENTANAS`. Un valor que no es
ninguno de los dos no deja arrancar la cámara (error en el log). Con una cámara que no detecta paradas (la 8 de bolsones,
o Maestros → Cámaras sin "detecta paradas") no corre ningún detector: sólo cuenta, con cualquiera de los dos valores.

Con `VENTANAS` usa el mismo detector con histéresis que la 09: 2 ventanas (20 s) para **abrir** una parada, pero 6
ventanas (60 s) de marcha para **cerrarla** (regla A). Con una parada abierta las mangas no se cuentan (regla F).

#### 8.1.1 Detector `VENTANAS` (default): reglas de parada y ajuste del conteo (19/11/2026)

Caso que las motivó, **13/11 11:08-11:23**: una sola parada real (rodillo quieto 11:08:21, vuelve a girar 11:21:58).
Entre 11:10 y 11:14 un operario limpió la mesa con aire comprimido y tapó las zonas: el sistema vio "marcha" de 20 y
40 s, partió la parada en tres y contó 22 mangas falsas. La detención automática nació con inicio **11:14:43** (la
tercera parte) en vez de 11:08.

| Regla | Parámetro (`Camaras[T2-CAM10]`) | Valor | Qué hace |
|---|---|---|---|
| **A** | `Analisis:VentanasParaConfirmarArranque` | 6 (60 s) | ventanas seguidas en marcha para cerrar una parada abierta (o suspendida por un corte de video). El cierre se fecha al inicio de esa marcha, como antes. Abrir sigue pidiendo `VentanasParaConfirmar` (2). 0 = igual que `VentanasParaConfirmar` (la 09 queda así). |
| **E** | `Mangas:FraccionRodilloGiraParaMarcha` | 0.9 | la ventana es MARCHA sólo si el rodillo giró en ≥ 90 % de sus cuadros; si no, PARADA. 0 = regla vieja (alcanzaba con no estar quieto la mitad). |
| **F** | `Mangas:DescontarMangasEnParada` | true | con la parada ya abierta las mangas no cuentan: las ventanas de un arranque sin confirmar se retienen (hasta 60 s) y, si la máquina vuelve a parar, van a los minutos sin mangas y con el estado de la parada. Si el arranque se confirma, cuentan todas. La ventana que abre la parada conserva sus mangas (las últimas reales). |
| conteo | `Mangas:UmbralPasoAlto` / `SegundosMinimosEntrePasos` | 15 / 2.0 (antes 12 / 1.2) | una manga que "rebota" ~1,4 s después de caer se contaba dos veces |

`UmbralRodilloGira` queda en 6: en el 13/11 daba lo mismo con 4, 6 u 8. Fps y zonas sin cambios.

**Validación** con la cadena real del servicio (`tools/ValidarConteoCamara`: FuenteFfmpeg → VigilanteVideo →
ProcesadorMangas → DetectorParadas → AcumuladorMinutos, detector `VENTANAS`) sobre video grabado:

| Día / tramo | Real | Antes | Después |
|---|---|---|---|
| 14/11 10:10-11:29, mangas | 1661 | 1699 (+2,3 %) | 1661 (0,0 %) |
| 14/11 parada corta y empalme 10:26-10:32 | 103 | 139 | 104 |
| 14/11 marcha normal (3 tramos, 10:10-10:26, 10:32-11:29) | 1558 | 1560 | 1557 |
| 14/11 video entero 09:53-11:39 | 2219 | 2259 (+1,8 %) | 2217 (-0,1 %) |
| 13/11 paradas 11:08-11:28 | 1 (+ una corta 11:26) | 3 (+ la corta) | 1 (11:08:13-11:23:03) + la corta |
| 13/11 detención automática, inicio | 11:08 | 11:14:43 | 11:08:13 |
| 13/11 mangas 11:08-11:23 | 5 | 26 | 4 |
| 13/11 segundos de marcha en la parada | 0 | 70 | 0 |

El 18/11 la máquina contó 10.000 y el sistema 10.181 (+1,8 %) con los parámetros viejos: mismo orden que el 14/11.

**Costos aceptados**: un arranque real de menos de 60 s queda dentro de la parada y sus mangas no se cuentan (a
ritmo normal, ~20 por arranque de 50 s). La parada puede empezar hasta una ventana antes (13/11: 11:08:13 con el
rodillo quieto desde 11:08:21). Los minutos de un arranque se mandan hasta 60 s más tarde (se retienen hasta
confirmarlo); el cierre de la parada llega 40 s más tarde que antes, con la misma hora de fin.

#### 8.1.2 Detector `MANGAS` (T-784, opcional, para probar)

Las paradas no salen de las ventanas sino de las mangas, cuadro a cuadro, para que cada microparada quede con su inicio
y fin reales (la histéresis de 2 ventanas junta microparadas seguidas y descarta las de menos de 20 s: caso del 13/11,
11:08 a 11:14). Se activa por cámara en `Camaras[T2-CAM10]`:

```json
"Mangas": { "DetectorParadas": "MANGAS", "SegundosSinMangasParaParada": 10, "MangasParaReanudar": 2, "SegundosRodilloQuietoParaParada": 5 }
```

(en el servidor, en `appsettings.local.json`, dentro del elemento de la 10 de `ConteoCamara:Camaras`; reiniciar el
servicio). Para volver, `"DetectorParadas": "VENTANAS"` o sacar la clave.

| | Regla | Parámetro (`Mangas:`) |
|---|---|---|
| Para | 10 s o más sin mangas, o con el rodillo quieto 10 s seguidos | `SegundosSinMangasParaParada` = 10 |
| Inicio | la última manga que salió (o el primer cuadro con el rodillo quieto) | |
| Arranca | 2 mangas seguidas a menos de 10 s una de otra; el **fin** es la primera. Una manga suelta no corta la parada | `MangasParaReanudar` = 2 |
| Tipo | `PARADA` si el rodillo estuvo quieto 5 s seguidos durante la parada; si no, `SIN_MANGAS` | `SegundosRodilloQuietoParaParada` = 5 |
| Mínimo | no hay: todo lo que cumple la definición se informa; el umbral de detención lo aplica la API | |

Corte de video o imagen congelada con la parada abierta: queda suspendida y, si el video vuelve antes de 120 s con la
máquina todavía parada, sigue la misma (mismo identificador). Si al volver ya estaba produciendo, o el corte fue más
largo, se cierra donde se perdió el video con `FinIncierto`. Las ventanas de 10 s siguen dando el estado de cada minuto
(con la regla E). El conteo es el mismo (15/4 y 2,0 s).

**Con `MANGAS` no aplican las reglas A ni F**: un arranque corto (o la limpieza con aire del 13/11) cierra la parada y
las mangas se cuentan siempre, también con la parada abierta (las ventanas no se retienen). Adaptar F a este detector
pide retener las ventanas hasta saber si el arranque se confirma con otra lógica de confirmación por mangas; queda para
cuando se pruebe en planta. **No se validó con video**: antes de pasarlo a una cámara productiva, correr
`ValidarConteoCamara simular ... --variante ventanas --variante t784:Mangas:DetectorParadas=MANGAS` sobre los videos
del 13 y 14/11 y comparar.

**Por qué las dos señales (OR):** en el 02-03/11 se vieron paradas con el rodillo girando y sin mangas (09:55, 05:20,
22:10, 23:15: todo quieto menos el rodillo) y paradas con el rodillo quieto (02:28 a 02:36, 23:10). Mirar sólo el
rodillo pierde las primeras; mirar sólo las mangas no distingue el tipo. **Empalme**: el rodillo sigue y las mangas
salen más espaciadas (cada ~7 s) pero siguen saliendo, así que no se abre parada; si dejan de salir dos ventanas seguidas
(`VENTANAS`) o 10 s o más (`MANGAS`) queda como microparada (registrada, sin detención). Recién al umbral (5 minutos) se crea la detención.

Validar un cambio de parámetros con video grabado (en la PC de desarrollo, no en el servidor):
`ValidarConteoCamara decodificar --video c10.ps --ffmpeg ffmpeg.exe --salida c10.raw` y después
`ValidarConteoCamara simular --raw c10.raw@2026-11-14T09:53:38-03:00 --variante antes:Mangas:UmbralPasoAlto=12 --variante despues --ref eventos.txt --tramo "T=2026-11-14T10:10/2026-11-14T11:29"`
(ver el encabezado de `tools/ValidarConteoCamara/Program.cs`).

### 8.2 Detención automática

1. Mientras la máquina sigue parada, cada lote lleva la parada **en curso** (`paradasEnCurso`: inicio y última hora
   vista). Cuando llega al umbral del punto de control (`MinutosUmbralDetencion`, 5 por defecto) y el punto tiene
   `CreaDetenciones`, la API da de alta la detención **sin esperar el arranque**. Para probar en planta el umbral se
   puede cargar en segundos (T-798: un solo campo `CAM_Camaras.UmbralDetencionSegundos`, 30 a 14400, Maestros → Cámaras; el script 36 migró
   segundos o minutos × 60). El umbral efectivo lo decide `DetencionCamaraReglas.UmbralSegundos`.
2. La detención nace en `PENDIENTE_JUSTIFICACION` ("Pendiente de declaración"), `OrigenRegistro = CAMARA`, con
   línea (la del punto), fecha y turno de la hora de parada, `FechaHoraParada` y **maquinista del turno**. Quedan
   vacíos el equipo, el tipo y detalle de falla, la descripción, la hora de arranque y los minutos (0).
3. **Idempotente**: `IdentificadorParadaCamara` (punto + inicio UTC) es único en `mnt.DET_Detenciones`. Un reenvío o la
   misma parada cerrada no la duplican; una detención eliminada no se vuelve a crear.
4. Cuando la máquina arranca, la parada cerrada guarda el arranque visto en `FechaHoraArranqueDetectada`. Es **sólo
   una sugerencia**: la hora de arranque la declara el operador (botón "Usar la de la cámara").
   **T-1226**: se guarda **siempre** que llega la parada cerrada: también con `FinIncierto` (corte, imagen congelada o
   re-anclado del reloj de los cuadros cerca del arranque; antes quedaba vacío y la detención "seguía parada" hasta el
   fin del turno), y entonces queda **dudosa** (línea en el historial; aviso en *Declarar detención*, calculado desde
   `CAM_Paradas.FinIncierto`), y también si el operario ya la declaró (no cambia lo declarado). Control: el job de
   turnos cierra las que hayan quedado abiertas con su parada ya cerrada y avisa en el log de las en curso sin novedades
   (`ControlDetencionesCamara`, ver `deploy/T-1226_INSTALAR.md`).
5. Todas las paradas quedan en `mnt.CAM_Paradas`, micro y grandes, con el umbral efectivo de ese momento
   (`UmbralSegundos`) y la marca `SuperaUmbral` (T-784; columnas creadas por el script 31 de T-798). Es un snapshot: si después cambia el umbral, la
   marca no cambia. Las que no llegan al umbral son **microparadas**: no crean detención ni se le piden declarar.

**Maquinista** (`DetencionCamaraReglas.ElegirMaquinista`): la asignación de la línea para el turno de la parada; si
hay dos (error de carga), la asignada más recientemente y se deja escrito en el historial; si no hay, la única
asignación de la línea sin turno fijo; si no, vacío, y al declarar queda el operador que declara si está asignado.

**Declaración** (`POST api/detenciones/{id}/declarar`): equipo, tipo y detalle de falla, descripción (obligatoria) y
hora de arranque HH:mm (o minutos). Pasa a `REGISTRADA`, se calcula `MinutosEfectivos` y se aplican las reglas de
análisis como en cualquier detención. Valida la línea asignada del operario en backend.

**Pantallas**: *Mis pendientes* → solapa **Pendiente de declaración** (primera), filtrada por las líneas del usuario
(administrador o supervisor sin líneas: todas). *Declarar detención* (`/detenciones/{id}/declarar`). **Aviso de fin
de turno**: banner en todas las pantallas cuando faltan 30 min o menos y hay pendientes (no bloquea nada).

### 8.2.1 Detenciones mirando solo el rodillo (T-1253, script 50)

Tilde por **línea** en Maestros → Líneas, *Detenciones: mirar solo el rodillo* (`ABM_Lineas.DetencionSoloRodilloDesde`: null = NO;
con fecha = SÍ desde ese instante). Con SÍ, una parada `SIN_MANGAS` (rodillo girando, no pasan mangas) que empezó desde el tilde
**no es detención ni microcorte**, dure lo que dure; `PARADA` (rodillo quieto) sigue como siempre con el umbral de la cámara.
Tango 1 y 2 en SÍ, Tango 3 en NO (no tiene el dato del rodillo). La regla es de la API (`DetencionSoloRodilloReglas`); el
servicio no cambia y sigue mandando todas las paradas con su tipo.

- **Snapshot**: la ingesta guarda en cada parada `CAM_Paradas.NoCuentaSoloRodillo` (1 = no cuenta; 0 = línea tildada y cuenta;
  null = línea sin tilde o parada anterior al script 50). Destildar o volver a tildar no cambia lo ya registrado; las detenciones
  creadas tampoco (insert-only).
- **En curso**: una parada en curso `SIN_MANGAS` no crea detención; si se para el rodillo la cámara la manda como `PARADA` (el tipo de
  una parada abierta pasa a PARADA y no vuelve) y ahí se crea, con el **inicio de la parada** (cuando dejaron de salir mangas) y el
  umbral contado desde ese inicio. Una detención que ya existía se sigue (cierre, corte de turno, T-1226) aunque sea SIN_MANGAS.
- **Dónde no cuenta**: detenciones automáticas, microcortes del tablero (operador y gerencial) e indicadores (Presupuesto vs. real,
  Excel, PDF, detalle del turno), microcortes por cámara del modal, filtros de *Paradas y producción (cámara)* (la parada se lista
  con "No cuenta (rodillo girando)" y no suma en "sin detención") y las marcas del gráfico de velocidad (T-1252: una parada del
  gráfico que sólo tapa paradas que no cuentan no se marca por duración). La **velocidad** no cambia: esos minutos sin marcha
  siguen en 0. La indisponibilidad sale de las detenciones: no cambia más que por las detenciones que no se crean.
- **Aviso** en Maestros → Líneas si ninguna cámara habilitada de la línea detecta paradas, o si la que detecta va por pasos con la
  calibración sin rodillo (`Mangas.UsarRodillo = false`): todas sus paradas saldrían SIN_MANGAS. Avisa, no bloquea.
- **Límites**: la hora de la detención es la de "sin mangas", no la del rodillo quieto (eso pediría cambiar el servicio). Una parada en
  curso SIN_MANGAS todavía abierta puede verse marcada en el gráfico hasta que llega cerrada.

### 8.3 Cámara congelada o sin video

- **Congelada**: si durante 6 s ningún píxel cambia más de 4 entre cuadros (una imagen viva siempre cambia: el reloj de
  la cámara avanza cada segundo y hay ruido; con la máquina y el rodillo quietos la diferencia máxima medida fue 15),
  esos cuadros se descartan antes de analizarlos: **no hay parada ni detención falsa**. Se abre una alerta `CONGELADA`
  y se cierra cuando la imagen cambia 1 s seguido (un cuadro clave del códec no la cierra).
- **Sin video**: 60 s sin cuadros del NVR abren una alerta `SIN_VIDEO` ("pérdida de conexión de cámara"); se cierra
  con el primer cuadro. Las alertas se guardan en `mnt.CAM_Alertas` y se ven en Mis pendientes y en Paradas (cámara).
- **T-1253 alertas · cierre por la API**: el estado de la SIN_VIDEO del servicio está en memoria: si el servicio (o la cámara) se
  reinicia con la alerta abierta no manda nunca el cierre (y si arranca sin video abre otra con otro inicio); lo mismo si el lote
  del cierre se aparta como rechazado. Caso T1-CAM28: abierta desde el 24/12 12:30:57 con la cámara en vivo. Ahora la API cierra
  la SIN_VIDEO abierta cuando hay **2 minutos seguidos con video** (todos los carriles con `SegundosSinSenal` ≤ 30) que empiezan
  después de su inicio, con **fin = el primero de esos minutos** (`AlertaSinVideoReglas.FinPorVideo`; mira los minutos guardados
  por ventanas de un día desde el inicio, hasta 31 días; idempotente, no reabre ni duplica). Configurable en la API:
  `AlertasCamara:MinutosConVideoParaCerrar` (2), `SegundosSinSenalMaximos` (30), `DiasMaximosHaciaAtras` (31). El servicio no cambia.
- **Cartel del tablero**: la SIN_VIDEO se ve abierta y 2 minutos después del cierre (`Tablero:MinutosHisteresisAlertaSinVideo`); los
  cortes seguidos (menos de 2 min entre uno y otro) son un solo cartel con el "desde" del primero: no parpadea con video inestable.
  Dice "desde las HH:mm" si el corte es de hoy y "desde el dd/MM HH:mm" si no (también en Mis pendientes). CONGELADA, SIN_DATOS y
  SIN_CONFIGURACION: como antes (sólo abiertas; SIN_DATOS/SIN_CONFIGURACION las sigue cerrando el primer minuto). Una CONGELADA
  también podría quedar huérfana si el servicio muere de golpe (al pararse bien la cierra): no se cierra por la API.

### 8.4 Configuración (`appsettings.json` → `ConteoCamara:Camaras`)

La sección común (`Fuente`, `Analisis`, `Vigilancia`, `Api`) vale para todas; cada cámara pisa lo suyo. La 09 sigue
leyendo sus carriles de `zonas-camara.json` y conserva la carpeta `pendientes\`; las demás usan `pendientes\<código>`.
> **T-798 etapa 4**: `Activa` ya no existe (si viene, se ignora y se loguea): la habilitación está en Maestros →
> Cámaras. Los ejemplos de abajo con `PuntoControl`/`Activa` son históricos; ver la sección 11.

La 10 venía **apagada** (`"Activa": false`) hasta que el usuario del servicio tenga permiso sobre el canal 10. Para
encenderla, en `appsettings.local.json` del servidor:

```json
{ "ConteoCamara": { "Camaras": [ { "PuntoControl": "T2-CAM09" }, { "PuntoControl": "T2-CAM10", "Activa": true } ] } }
```

Probar sin instalar: `.\PSAG.Mantenimiento.ConteoCamara.exe vivo --camara T2-CAM10 --segundos 120` o
`procesar --camara T2-CAM10 --archivo c10.mp4 --inicio 2026-11-03T02:25:00-03:00 --eco`.

**Umbral, cuerpo y número de cámara**: Web → Maestros → Cámaras → editar `T2-CAM10` (T-798 etapa 4).

## 9. Eficiencia por turno en el Dashboard (reunión 03/11, script 28)

> **T-798 etapa 4**: `ObjetivoPorHora` se quitó de las cámaras. La tarjeta del Dashboard pasa a "Producción por cámara"
> y muestra contadas, minutos con datos, paradas y microcortes **sin objetivo ni %**; un turno sin minutos dice
> "Sin datos" (nunca 0). El objetivo y la eficiencia vuelven en la etapa 5 desde `PRD_ParametrosLineaProducto`. Lo que
> sigue describe el cálculo anterior.

- **Fórmula** [8:31]: eficiencia = contadas en el turno / objetivo del turno; objetivo = `ObjetivoPorHora` (Maestros →
  Calidad → cámara) x horas programadas del turno.
- **Horas programadas del turno** (`EficienciaCamaraCalculador.MinutosProgramadosTurno`): misma regla que las horas del
  día (T-541/T-542). Duración del turno si el calendario de la línea lo incluye ese día (sin calendario, todos los
  turnos activos); 0 si no. Con excepción del día (EXCEPCION/HISTORICO), las horas del día se reparten entre los turnos
  en proporción a su duración, sin pasar la duración del turno; 0 h = no programado.
- **Turno de noche**: es del día en que empieza (21:00 del día a 05:00 del siguiente). Se cuentan los minutos con ese
  `TurnoId` materializado dentro de esa ventana (no se recalcula el turno).
- **Sin objetivo** (`ObjetivoPorHora` vacío): estado `SIN_OBJETIVO`, el % viene vacío y el Dashboard dice "Falta cargar
  el objetivo" (nunca 0 %). Objetivo 0 (turno no programado): `NO_PROGRAMADO`, sin dividir por cero.
- **Paradas y microcortes**: minutos de todas las paradas de la cámara recortadas al turno (`MinutosParada`), y de
  ellos los de microparadas (`MinutosMicroparadas`, T-784); microcortes = paradas que empezaron en el turno y no
  llegaron al umbral **guardado al registrarlas** (`SuperaUmbral`; las anteriores al script 31 de T-798 se comparan con el umbral
  actual). Los reportes deciden si toman las microparadas. *Paradas y producción (cámara)* filtra por umbral.
- **Unidad**: `MetodoConteo` del punto (`CARRILES` = rollos, `MANGAS` = mangas). Vacío: 1 carril con datos = mangas,
  más = rollos.
- **API** (histórica): `GET api/conteo-camara/eficiencia`. **T-798 etapa 5: se quitó.** La eficiencia sale de los
  indicadores (`GET api/indicadores/turno/{id}` y `GET api/indicadores/produccion`): objetivo del parámetro línea +
  producto (snapshot en el tramo, prorrateado por minutos) vs. la producción oficial del turno (`PRD_ProduccionesTurno`,
  que se llena con la cámara `CuentaProduccionOficial` al cerrar cada tramo y la valida el supervisor). Las paradas y
  microparadas por cámara siguen en *Paradas y producción (cámara)* (`GET api/conteo-camara/paradas`).
- **T-803 · Microcortes en el presupuesto vs. real**: `GET api/indicadores/produccion` trae en cada fila (y en el total)
  `Microcortes`, `SegundosMicrocortes` y `MinutosMicrocortes`: paradas de cámara del `TurnoProduccionId` que no llegaron al
  umbral (`DetencionCamaraReglas.SuperaUmbral`). Por turno, día, línea y total: todos los del turno. **Por producto** (o
  filtrando un producto): los que **empezaron dentro de un tramo** de ese producto (las paradas tienen hora); "Sin producto
  (a completar)" lleva los de los turnos sin tramos. **Null (no 0)** si ninguna línea de la fila tiene cámara de conteo.
  *Dashboard → Presupuesto vs. real* muestra una sola tabla con esa columna; el detalle por cámara está en el modal
  "Detalle" del turno.

## 10. Cámara 8: bolsones para la eficiencia (T-785)

Ferretti (16/11, punto 1): la eficiencia cuenta **mangas** (cámara 10) y **bolsones** (cámara 8). La cámara 8 reemplaza a
la 09 en la eficiencia. IT habilitó la cámara 8 en el grabador el 10/11.

- **Método `BOLSONES`**: el mismo contador de pasos que las mangas (movimiento medio en la zona `Mangas:Mesa`, con
  histéresis `UmbralPasoAlto`/`UmbralPasoBajo` y `SegundosMinimosEntrePasos`), sin rodillo y **sin paradas**: las paradas
  y las detenciones las da la cámara 10. Los bolsones van a `mnt.CAM_ConteosMinuto` de la cámara `T2-CAM08` (carril 1).
- **Canal sin fijarlo en el código**: `Fuente:Canal = 8` en la entrada de la cámara (`appsettings.json`, o
  `appsettings.local.json` en el servidor). El repo la trae **apagada** (`"Activa": false`), como la 10 al principio.
- **API y Dashboard**: con el punto `T2-CAM08` (método *Bolsones*, objetivo por hora de bolsones), la eficiencia por turno
  muestra la cámara 10 en mangas y la 8 en bolsones, cada una con su objetivo. La producción del turno
  (`GET api/conteo-camara/produccion`) también sale por cámara, con su unidad.
- **Reemplazo de la 09**: el tilde *Cuenta para la eficiencia* (`IncluirEnEficiencia`) se quitó en T-798 (etapa 1).
  Lo reemplaza `CAM_Camaras.CuentaProduccionOficial` en la etapa 4 (cámaras unificadas). Hasta entonces, para sacar
  la 09 de la eficiencia se le borran el objetivo y el método (o se la desactiva).

### 10.1 Para probar con la cámara real (Francisco)

Desde `C:\PSAG\ConteoCamara`, con la versión nueva instalada y el usuario del NVR con permiso sobre el canal 8:

1. Foto: `.\PSAG.Mantenimiento.ConteoCamara.exe foto --camara T2-CAM08 --salida C:\temp\cam08.jpg`.
   - Anotar la resolución de la foto. Si no es 2560x1440, poner `Mangas:AnchoImagen` y `AltoImagen` de la 8.
2. En la foto, elegir un rectángulo por donde cruza **cada bolsón una sola vez**: una franja de la cinta, sin gente ni
   máquinas que se muevan. Cargarlo en `Mangas:Mesa` (X, Y, Ancho, Alto, en píxeles de la foto) en `appsettings.local.json`:

   ```json
   { "ConteoCamara": { "Camaras": [ { "PuntoControl": "T2-CAM09" }, { "PuntoControl": "T2-CAM10" },
     { "PuntoControl": "T2-CAM08", "Activa": true, "Mangas": { "Mesa": { "X": 0, "Y": 0, "Ancho": 0, "Alto": 0 } } } ] } }
   ```

   Las cámaras se combinan por posición (09, 10, 8): si el `appsettings.local.json` del servidor ya tiene algo (por
   ejemplo, la 10 con `"Activa": true`), agregar la tercera entrada y conservar lo demás.

3. Probar sin mandar nada: `.\PSAG.Mantenimiento.ConteoCamara.exe vivo --camara T2-CAM08 --segundos 300`.
   - Contar a mano los bolsones de esos 5 minutos y comparar con el total que imprime.
4. Ajustar si no coincide:
   - si cuenta de más: subir `UmbralPasoAlto` o `SegundosMinimosEntrePasos` (hoy 2 s: un bolsón no puede pasar más seguido que eso);
   - si cuenta de menos: bajar `UmbralPasoAlto`.
5. Si hay video grabado de la 8: `procesar --camara T2-CAM08 --archivo c08.mp4 --inicio <hora> --eco` repite la prueba sin la cámara en vivo.
6. Con el conteo bien:
   - (T-798) en Maestros → Cámaras, dar de alta o editar la `T2-CAM08`: línea Tango 2, canal 8, función CONTEO,
     magnitud BOLSONES, método PASOS, sin paradas, *Habilitada*; producción oficial de BOLSONES si corresponde (desde
     T-1143 sólo después de validarla contra un conteo manual y agregar `PASOS:BOLSONES` en `Camaras:CombinacionesValidadas`
     de la API: sección 13);
   - sacarle a la 09 la producción oficial (o deshabilitarla);
   - reiniciar `PSAG_ConteoCamara`.
   (El script 33 viejo de T-785 y el alta en Maestros → Calidad ya no aplican: ver la sección 11.)


## 11. Cámaras unificadas (T-798 etapa 4, script 36)

**Maestro único `CAM_Camaras`** (Web → Maestros → Cámaras): cada cámara es un dispositivo con código, línea, equipo que
mira, canal del grabador y función (CONTEO o CALIDAD). Las de conteo dicen qué cuentan (`Magnitud`: MANGAS, ROLLOS,
PAQUETES, BOLSONES, PALLETS), cómo (`CARRILES` o `PASOS`), carriles, si detectan paradas, si crean detenciones y desde
qué umbral (un solo campo en segundos, 30 a 14400; vacío = 5 min) y si son la **producción oficial** de su magnitud en
la línea (una sola por línea y magnitud). Los puntos de control de calidad ya no tienen datos de cámara: eligen qué
cámara usan (opcional). La pantalla muestra el **último dato recibido** (verde ≤ 5 min, amarillo ≤ 30 min, rojo).

**`Habilitada` es la única fuente de verdad** de qué corre el servicio:

1. Al arrancar y cada `ConteoCamara:Api:MinutosRefrescoConfiguracion` (5) el servicio pide
   `GET api/camaras/configuracion` con `X-Clave-Ingesta` (la misma clave de la ingesta). La API devuelve las cámaras
   activas y habilitadas: `codigo`, `nombre`, `lineaId`, `lineaNombre`, `canal`, `funcion`, `magnitud`,
   `metodoDeteccion`, `cantidadCarriles`, `detectaParadas`, `creaDetenciones`, `umbralDetencionSegundos` (efectivo).
2. Corre **sólo** las de CONTEO que además tienen calibración local en `ConteoCamara:Camaras` (por `Camara`, sin
   distinguir mayúsculas). Si se deshabilita una, la detiene (manda lo pendiente); si se habilita, la arranca.
3. Una habilitada **sin calibración local** se loguea y se manda la alerta `SIN_CONFIGURACION` (una vez por arranque; la
   API no la duplica mientras siga abierta y la cierra cuando llegan minutos de esa cámara).
4. El canal sale de la API si la entrada local de la cámara no define `Fuente:RutaRtsp` ni `Fuente:Canal`.
5. Si la API no responde, sigue con la **última lista conocida** (`pendientes\camaras-configuracion.json`). Sin API ni
   lista guardada (primer arranque con la API caída) no corre ninguna y reintenta cada 30 s.

**Ingesta** (`POST api/conteo-camara/ingesta`): acepta `camara` (nuevo) o `puntoControl` (viejo: la cámara se busca por
ese código, la migración lo conservó) y en cada minuto `cantidad` (nuevo) o `rollos` (viejo). Rechaza (400) si la
cámara no existe, está inactiva, **no está habilitada** o es de calidad. Cada minuto y cada parada cuelgan del turno de
producción de su hora (`AsegurarTurno`: si no había, lo abre el SISTEMA). Actualiza `UltimoDatoRecibido`. Las
detenciones automáticas guardan `CamaraId` y usan el umbral de la cámara. Respuesta: además `minutosSinTurno`.

**Alerta `SIN_DATOS`**: el job de la API (el de turnos de producción, cada minuto) abre la alerta si la línea tiene un
turno ABIERTO y su cámara de producción oficial (habilitada) no manda minutos hace más de
`TurnosProduccion:MinutosSinDatosCamara` (5). Se cierra cuando llega un minuto. **Sin datos no es producción cero**: un
minuto con cantidad 0 es un dato y no abre la alerta.

### 11.1 Cambios en el appsettings del servidor (`C:\PSAG\ConteoCamara`)

| Antes | Ahora |
|---|---|
| `"PuntoControl": "T2-CAM10"` | `"Camara": "T2-CAM10"` (se sigue aceptando `PuntoControl`; si vienen las dos, gana `Camara`) |
| `"Activa": true/false` por cámara | **se elimina**: se habilita en Maestros → Cámaras (si queda, se ignora y se loguea) |
| — | `Api:MinutosRefrescoConfiguracion` (opcional, 5) |

El `appsettings.json` del repo trae la calibración de la 09, la 10 y la 8 sin `Activa`. En el
`appsettings.local.json` del servidor conviene reemplazar `PuntoControl` por `Camara` y borrar `Activa` (no es
obligatorio el mismo día: se leen igual). **Antes de arrancar el servicio nuevo**, dejar habilitadas en Maestros →
Cámaras sólo las cámaras que tienen que correr (las que tenían `"Activa": true`): el script 36 pone
`Habilitada` = `Activo` del punto viejo, que puede no coincidir.

### 11.2 Script 36

Ver `database/README.md`. Migra los puntos que eran cámaras a `CAM_Camaras` conservando el código, repunta conteos,
paradas, alertas y detenciones, cuelga conteos y paradas del turno de producción y recién al final borra las columnas
viejas. Rollback: `36_t798_camaras_rollback.sql`.

## 12. Cámaras configurables desde Maestros (script 46, pedido del 01/12/2026)

Reunión del 01/12/2026 con Emiliano: cada cámara se tiene que poder conectar, calibrar y decir qué hace **sin programar**,
para poder activar más cámaras (la 7, la 8, otras líneas) con el mismo modelo. Antes, lo que corría el servicio
dependía del `appsettings` del servidor (calibración, ruta del grabador, método) y en Maestros sólo estaba el tilde de
habilitada.

### 12.1 Qué hace cada cámara: tres tildes combinables

| Tilde | Qué graba | Necesita |
|---|---|---|
| **Detecta paradas** (+ *crea detenciones* desde un umbral) | `CAM_Paradas` y, si llega al umbral, `DET_Detenciones` pendientes | Método (PASOS o CARRILES) y calibración |
| **Cuenta** (mangas, rollos, paquetes, bolsones, pallets) | `CAM_ConteosMinuto.Cantidad`; si es la *oficial*, la producción del turno | Qué cuenta, método y calibración |
| **Controla calidad** (+ *qué defecto busca*) | Registros de calidad por su punto de control | Modelo de calidad (o ninguno = detector externo) |

- Se pueden combinar (ej. la 10: paradas + mangas; la 8: sólo bolsones; la 7: paquetes + calidad).
- Una cámara que **sólo detecta paradas** manda minutos igual (estado y segundos), pero con `Cantidad = 0`: no suma producción.
- Una cámara que **sólo controla calidad** no la corre el servicio de conteo (la API le rechaza minutos).
- Reemplaza `CAM_Camaras.Funcion` (CONTEO/CALIDAD). Por compatibilidad la API sigue mandando `funcion` calculada
  (CONTEO = la analiza el servicio): un servicio de antes del 46 sigue andando igual.
- **Modelos de calidad** (`CAM_ModelosCalidad`): la lista desplegable. Cada modelo nuevo lo agrega desarrollo por
  script cuando está hecho. El 46 carga `FALTANTE_PAQUETE_BOLSON` y `FALTANTE_ROLLO_PAQUETE` en `EN_DESARROLLO`.

### 12.2 Conexión: grabador, canal y stream

- **Grabadores** (`CAM_Grabadores`, Maestros → Cámaras → Grabadores): código, **tipo** (NVR IP o DVR analógico),
  **host/IP**, puerto RTSP y **credenciales**. Desde el script 48 (T-1150) cada grabador tiene su **usuario y clave**
  (la clave cifrada en la base, ver 12.9); el archivo `.env` del servidor queda como **respaldo**. Detalle en 12.9.
- **Host y clave van juntos.** Con usuario y clave de la base se usa el host de Maestros (cambiar la IP obliga a volver a
  cargar la clave). Con el `.env` de respaldo, la clave sólo se usa si el `NVR=` del archivo es el host del grabador; si
  no, la cámara no arranca y avisa con SIN_CONFIGURACION ("no es el del archivo de credenciales"). Así, cambiar la IP de
  un grabador en Maestros nunca manda la clave de un archivo a otro equipo. Por eso Tango 1 y Tango 3 no andaban con un
  único `nvr.env` (el del .67): necesitan usuario y clave en Maestros o un archivo propio con su `NVR=`.
- Host: se acepta `172.16.9.68`, `http://172.16.9.68` o `172.16.9.68:554` (se guarda el host; un puerto explícito sin
  protocolo o con `rtsp://` pasa a *Puerto RTSP*; el `:80` de un `http://` es la web del grabador y se ignora). No se
  acepta usuario ni clave en el host (`usuario@...`).
- La credencial (archivo) sólo admite letras, números, `-` y `_` (no rutas); la ruta RTSP sólo la ruta (sin `rtsp://`,
  usuario, `@`, `..` ni `//`).
- Cámara **con grabador**: el servicio usa host, puerto, credenciales y la ruta de Maestros. La ruta la arma la API:
  la **ruta propia** de la cámara si la tiene; si no, la del canal con la plantilla del grabador (tabla de 12.9) y el
  stream (`01` principal, `02` secundario).
- Cámara **sin grabador**: como antes del 46 (el archivo de credenciales del `appsettings`, con su host, y el canal de
  Maestros si la entrada local no trae ruta).
- Carpeta de los archivos de credenciales: la de `Fuente:ArchivoCredenciales`, o `Fuente:CarpetaCredenciales` si se carga.

### 12.3 Calibración desde Maestros

- `CAM_Camaras.CalibracionJson`: zonas y umbrales con la misma forma que una entrada de `ConteoCamara:Camaras`
  (`Fuente`, `Analisis`, `Mangas`, `Zonas`, `Vigilancia`), sólo con lo que se calibra. La pantalla la arma con campos
  (zona de pasos, rodillo, umbrales, carriles) y un dibujo a escala de la imagen con las zonas.
- **Lista blanca**: la API (`CalibracionCamaraReglas`) y el servicio (`CalibracionRemota`) rechazan cualquier clave que no
  sea de calibración (credenciales, `RutaFfmpeg`, `RutaRtsp`, `Api`...). Rangos: Fps 1-30, zonas dentro de la imagen,
  umbral bajo < alto, carriles 1-16 sin repetir, etc.
- **Precedencia** en el servicio: calibración local del `appsettings` (si hay) → encima, lo que trae Maestros. Lo que
  Maestros no trae queda como en el `appsettings`. Sin calibración local ni de Maestros, la cámara no corre
  (SIN_CONFIGURACION con el motivo). Una cámara nueva se puede configurar **sólo desde Maestros** (usa la sección común
  del `appsettings` como base).
- **Reinicio automático**: cada 5 minutos el servicio pide la configuración; si cambió la de una cámara (conexión,
  calibración, paradas) la detiene y la vuelve a arrancar con la nueva. Las demás siguen sin cortarse.

### 12.4 Pasar una cámara del appsettings a Maestros

1. Correr el 46 con la API detenida y publicar API, Web y servicio de este paquete.
2. Maestros → Cámaras → Grabadores → *Nuevo grabador*: `NVR-PLANTA`, tipo NVR IP, `172.16.9.67`, puerto 554 y el
   **usuario y clave** del grabador (desde T-1150; o, de respaldo, en *Avanzado* el nombre del archivo de claves que **ya
   usa el servicio** en `C:\PSAG\secretos`).
3. Editar la cámara: elegir el grabador y el canal. Sin tocar la calibración, sigue con la del `appsettings`.
4. Para calibrar desde Maestros: tildar *Calibrar desde acá*, copiar los valores del `appsettings` y ajustar mirando una
   foto de la cámara (`PSAG.Mantenimiento.ConteoCamara.exe foto --camara CODIGO`).
5. En el log del servicio: `cambió su configuración en Maestros → Cámaras; se reinicia` y `video recibido del NVR`.

### 12.5 Script 46

`database/46_camaras_configurables.sql` (idempotente): crea `CAM_Grabadores` y `CAM_ModelosCalidad`, agrega a
`CAM_Camaras` `Cuenta`, `ControlaCalidad`, `ModeloCalidadId`, `GrabadorId`, `StreamGrabador`, `RutaRtsp` y
`CalibracionJson`, migra `Funcion` (CONTEO → Cuenta, CALIDAD → ControlaCalidad) y elimina `Funcion` con sus CHECK.
Rollback: `46_camaras_configurables_rollback.sql` (antes de tocar verifica que cada cámara entre en el modelo viejo).
### 12.6 Calibrar mirando el video (script 47)

En *Editar cámara → Análisis del video → Calibrar desde acá* aparece el panel **Video de la cámara**:

1. Elegir **En vivo** o **De la grabación** (fecha y hora de planta; sirve cuando la línea está parada ahora) y los
   segundos (5 a 60, por defecto 30). **Traer video**. Usa la conexión **guardada** de la cámara.
2. El servicio PSAG_ConteoCamara (el único que recibe las credenciales del grabador, ver 12.9) pregunta cada 10 s si hay pedidos, baja
   el clip con ffmpeg (H.264, 960 px, 10 cuadros/s, sin audio, `-threads 2`, prioridad baja, tiempo máximo = segundos +
   60) y lo sube. Tarda unos segundos más que la duración pedida.
3. El video se repite en la pantalla con las zonas encima: **se arrastran** para moverlas y **se estiran desde la
   esquina**; los números de abajo se completan solos (siguen sirviendo para el ajuste fino). *Controles del video*
   permite pausar o adelantar (mientras está prendido, las cajas no se mueven).
4. **Guardar**: el servicio toma la calibración nueva en hasta 5 minutos.

Detalles:
- Grabación de un grabador Hikvision: `/Streaming/tracks/{canal}01/?starttime=AAAAMMDDTHHMMSSZ&endtime=...Z` con la
  **hora de planta** (el grabador la toma como local aunque lleve la Z). **A verificar en el servidor** la primera vez:
  desde la PC por VPN el puerto 554 está cerrado y no se pudo probar. En vivo usa la misma ruta que el conteo.
- El clip queda en `Camaras:CarpetaClips` de la API (por defecto `App_Data\ClipsCamaras`; en producción conviene
  `C:\PSAG\Mantenimiento\ClipsCamaras`, con permiso de escritura para el app pool). Sólo el último por cámara; sólo se
  ve por `GET api/camaras/{id}/clip` con sesión (Maestros → Cámaras, ver). Pedirlo requiere modificar cámaras.
- El servicio sube con la clave de ingesta (`POST api/camaras/configuracion/clips/{codigo}?pedido=...`); la API exige
  que sea el pedido en curso (uno viejo no pisa a uno nuevo), que sea MP4 y que pese menos de 25 MB (un clip real de 30 s pesa 0,7 MB).
- El servicio atiende hasta 3 pedidos a la vez. Si no responde en 4 minutos el pedido queda en error ("¿está andando y actualizado?") y se puede pedir
  otro. Entre pedidos de la misma cámara hay que esperar 20 s.
- ffmpeg del servicio: tiene que tener `libx264` (el *essentials* de gyan.dev lo trae; `Empaquetar-ConteoCamara.ps1` lo
  verifica).
### 12.8 Ver la cámara casi en vivo

En el mismo panel, el botón **En vivo** muestra una foto por segundo de la cámara con las zonas encima (también se
pueden arrastrar). Sirve para ver si la máquina anda, si se movió la cámara o si la zona cae donde pasan las cosas.

- **Efímero**: la última foto de cada cámara vive en memoria de la API (`VistasEnVivo`, singleton). No va a la base ni a
  disco. Si nadie la consulta en 15 s se descarta; si se reinicia la API, se pierde y la siguiente llega en un segundo.
- La Web consulta `GET api/camaras/{id}/vivo` cada segundo (con sesión, ver Maestros → Cámaras); esa consulta es la que
  le dice a la API que alguien está mirando. Como mucho **2 cámaras a la vez** (para no cargar al grabador).
- El servicio de conteo pregunta cada 2 s `GET api/camaras/configuracion/vivo` (clave de ingesta) qué cámaras se miran;
  para cada una mantiene un ffmpeg leyendo el **stream secundario** (`/Streaming/Channels/{canal}02`, liviano) a 1 foto
  por segundo (JPEG, 960 px como mucho, prioridad baja) y la sube a `POST .../vivo/{codigo}`. Cuando nadie mira, corta
  ffmpeg. Si no llega imagen en 20 s, avisa el motivo (sin rutas ni claves) y reintenta a los 10 s.
- La foto del stream secundario tiene otra resolución pero el mismo encuadre: se estira al tamaño de la imagen original
  y las zonas se ven en su lugar. Para ajustar fino, el clip (stream principal).
- Usa la misma conexión que el conteo (RTSP, puerto 554), así que no depende de permisos de fotos por HTTP del grabador.

### 12.9 Credenciales y tipo de cada grabador (T-1150, script 48)

Diagnóstico (T-789): el servicio usaba un único `nvr.env` (host del NVR de planta) y rechazaba todo grabador cuyo host
no fuera ése. La red respondía (RTSP 554 abierto en los tres), pero no andaban Tango 3 ni Tango 1. Verificado el
16/12/2026: los dos son DVR Hikvision DS-7332HQHI-K4 y el usuario de sistema ya ve su cámara (canal 28 en el .68, canal
29 en el .212). Modelo nuevo:

**Dónde están las credenciales**

| Grabador en Maestros | Credenciales que usa el servicio | Host que usa |
|---|---|---|
| Con usuario y clave | Las de la base (la API se las pasa descifradas) | El del grabador |
| Sin usuario y clave, con archivo | `<carpeta>\<credencial>.env` (`NVR=`, `NVR_USER=`, `NVR_PASS=`; el `NVR=` **tiene que ser el host del grabador**: si no, no arranca y avisa SIN_CONFIGURACION) | El del grabador (= el del archivo) |
| Sin grabador (cámara del appsettings) | `Fuente:ArchivoCredenciales` (como antes) | El `NVR=` del archivo |

- Columnas nuevas de `CAM_Grabadores`: `Tipo` (`NVR`/`DVR`, default `NVR`), `Usuario`, `ClaveCifrada`,
  `PlantillaRutaRtsp`; `Credencial` (el archivo) pasa a opcional. Usuario y clave van juntos, y tiene que haber usuario
  o archivo (CHECK en la base y validación en la API).

**Cómo se protege la clave**

- La API la cifra con **ASP.NET Core Data Protection** (propósito fijo `PSAG.Grabadores.Clave.v1`, anillo de llaves
  propio, aplicación `PSAG.Mantenimiento`). En la base sólo queda el texto cifrado.
- **Llaves**: carpeta `DataProtection:CarpetaLlaves` de la API (por defecto `C:\PSAG\secretos\dataprotection` en
  Windows). En Windows además se protegen con **DPAPI de máquina** (`DataProtection:ProtegerConDpapi`, true por defecto):
  copiadas a otro servidor no sirven. Permisos de la carpeta: sólo la cuenta con la que corre la API (y administradores).
  **Va en el backup del servidor**: sin esas llaves, las claves guardadas no se pueden descifrar y hay que volver a
  cargarlas en Maestros.
- Sin carpeta configurada (o sin permiso), la API **no guarda** la clave y lo dice ("falta configurar la carpeta de
  llaves..."). Nunca la guarda en claro.
- **Quién la ve**: nadie desde la Web. La API devuelve `tieneClave` (la pantalla muestra *Clave cargada*); en el
  formulario la clave es de sólo escritura (vacía = no se cambia; *Borrar usuario y clave* para volver al archivo). Si
  se cambia la IP de un grabador con clave, hay que volver a cargarla (una clave guardada no se manda a otro equipo).
- El **servicio de conteo** la recibe descifrada **sólo** por los endpoints internos `GET api/camaras/configuracion`
  (y `.../clips`, `.../vivo`), que no aceptan sesión de usuario: exigen la clave de ingesta (`X-Clave-Ingesta` contra
  `Calidad:ClaveIngesta`; sin ella 401, sin configurar 503). El servicio la tiene sólo en memoria: el cache
  `camaras-configuracion.json` se guarda **sin** la clave (si el servicio arranca con la API caída, las cámaras con
  clave de Maestros esperan a que la API responda; las de archivo `.env` arrancan igual).
- Si la API no puede descifrar (llaves cambiadas), manda el motivo en vez de la clave: la cámara no se conecta, **no**
  cae al `.env` y se alerta (SIN_CONFIGURACION).
- Nunca en logs: la API loguea el grabador, el host y si cambió la clave (sí/no); el servicio tapa la clave en el
  stderr de ffmpeg y no la pone en mensajes, huella ni cache (tests en `GrabadoresCredencialesTests` y
  `CredencialesGrabadorTests`).
- **Riesgo**: la clave viaja de la API al servicio por la red interna. Recomendación: API y servicio en el **mismo
  servidor** (`http://localhost`), o la API por **HTTPS**. La clave de ingesta es la misma que usa el detector externo
  de calidad: quien la tenga puede pedir la configuración (y las claves de los grabadores). Conviene que sólo la tengan
  el servicio de conteo y la API (propuesta: una clave de servicio propia para el conteo, distinta de la del detector).

**Tipo de grabador y ruta RTSP**

| Equipo | Ruta (principal) | Plantilla |
|---|---|---|
| NVR IP Hikvision (tipo NVR) | `/Streaming/Channels/{canal}01` (`02` = secundario) | fija: `/Streaming/Channels/{canal}{stream}` |
| DVR analógico Hikvision (tipo DVR, sin plantilla) | `/Streaming/Channels/{canal}01` | la de Hikvision |
| DVR Dahua (tipo DVR) | `/cam/realmonitor?channel={canal}&subtype=0` | `/cam/realmonitor?channel={canal}&subtype={subtipo}` |

- Marcadores: `{canal}` (obligatorio), `{stream}` = `01`/`02` y `{subtipo}` = `0`/`1` (principal/secundario; la
  vista en vivo usa el secundario). La plantilla es sólo la ruta (sin `rtsp://`, usuario ni host) y sólo para un DVR.
- La **ruta propia** de la cámara sigue mandando sobre la plantilla. El puerto RTSP (554) es el del grabador.
- **La ruta del DVR real de Tango 1 se confirma con IT** (marca y modelo). El video **grabado** (clip "de la
  grabación") se pide con la ruta de Hikvision (`/Streaming/tracks/...`): con una plantilla propia sólo hay clip en vivo.
- *Probar conexión* (que el servicio saque una foto al guardar) no se hizo: queda como propuesta. Hoy se prueba con
  **En vivo** (12.8) en una cámara del grabador.

**Configuración (DEV/tests)**

- API en DEV (Linux): `DataProtection__CarpetaLlaves=/workspace/dev-psag/app_data/dataprotection` (variable de
  entorno; sin DPAPI). Sin esa variable, en Linux no se pueden cargar claves (error claro).
- Tests: carpeta temporal por test (`ProtectorClavesGrabador` con `Path.GetTempPath()`).

## 13. Magnitudes y métodos: qué algoritmo cuenta cada cosa (T-1143, punto 3)

**El servicio elige el algoritmo por el MÉTODO de detección, no por la magnitud.** La magnitud (MANGAS, ROLLOS,
PAQUETES, BOLSONES, PALLETS) es sólo la etiqueta del conteo: el servicio la recibe (`CamaraRemota.Magnitud`,
`ConfiguracionCamaras.cs:27`) pero no la usa para decidir nada.

- `ConfiguracionCamaras.cs:240-245` (`PlanCamaras.AplicarMetodo`): `CARRILES` → `MetodosConteo.Carriles`; `PASOS` →
  `MetodosConteo.Mangas`, o `Bolsones` sólo si la calibración LOCAL (`appsettings`) dice `BOLSONES` y la cámara no detecta paradas.
- `ServicioConteo.cs:59-66` (`Analizadores.Crear`): Mangas y Bolsones → `ProcesadorMangas` (Bolsones sin detector de
  paradas); el resto → `ProcesadorConteo` (carriles).

### 13.1 Tabla magnitud × método

| Magnitud | PASOS (pulsos en una zona) | CARRILES (brillo por carril) |
|---|---|---|
| **MANGAS** | `ProcesadorMangas` · **validada** con video (cámara 10, 19/11/2026, 0 % con PasoAlto 15 y 2,0 s) | `ProcesadorConteo` · sin validar |
| **ROLLOS** | `ProcesadorMangas` · sin validar | `ProcesadorConteo` · **validada** (cámara 09, prueba de factibilidad T-610) |
| **BOLSONES** | `ProcesadorMangas` (método `BOLSONES` si la calibración local lo dice, sin paradas) · **sin validar** (cámara 08: no hay conteo manual) | `ProcesadorConteo` · sin validar |
| **PAQUETES** | `ProcesadorMangas` · sin detección propia ni validación | `ProcesadorConteo` · sin validar |
| **PALLETS** | `ProcesadorMangas` · sin detección propia ni validación | `ProcesadorConteo` · sin validar |

**Parámetros que usa cada algoritmo** (los mismos para cualquier magnitud; se calibran por cámara en Maestros o en el appsettings):

- **Pasos** (`Mangas:*`): zona `Mesa`; histéresis `UmbralPasoAlto` **15** / `UmbralPasoBajo` **4** (movimiento medio
  0-255) y `SegundosMinimosEntrePasos` **2,0** (dos pulsos más juntos son el mismo objeto). Con paradas: `Rodillo`,
  `UmbralRodilloGira` 6 y el detector `VENTANAS` (sección 8.1). Los valores por defecto son los de las **mangas** de la 10:
  un bolsón, un paquete o un pallet puede necesitar otra zona y otros umbrales.
- **Carriles** (`Zonas:*`, `Analisis:*`): un cuadrado por carril; ventana de 10 s, `AmplitudMinima` 8,
  `FrecuenciaNominalHz` **2,78** (rollos/s de la cortadora) y `FraccionMinimaNominal` 0,8. Están calibrados para **rollos**.

**CAM08 (BOLSONES, PASOS):** el 21/12 contó ~14/min (842/h) en producción. No es el ritmo de mangas (la 10: ~21/min) y
coincide con el objetivo de bolsones de SH 30 (6.500/turno = 13,5/min), pero **sin un conteo manual no se puede decir
que esté bien ni mal**. Contar "cada bolsón terminado" con otra lógica necesita un clip de la embolsadora y un conteo manual:
no se construyó nada para eso.

### 13.2 Protección: sólo una combinación validada puede ser la producción oficial

Lista de combinaciones validadas (`DeteccionMagnitudReglas`, Domain):

- **Siempre** (validadas con video, no se pueden sacar por configuración): `PASOS:MANGAS` y `CARRILES:ROLLOS`.
- **Más** las de `Camaras:CombinacionesValidadas` del appsettings de la API (formato `MÉTODO:MAGNITUD`, sin distinguir
  mayúsculas). **Por defecto no hay ninguna más: `PASOS:BOLSONES` NO está** (no se validó). Un valor que no es un método
  y una magnitud conocidos se ignora y se loguea al arrancar (la API loguea también la lista efectiva).

Qué pasa:

| Dónde | Combinación no validada |
|---|---|
| **API** `POST/PUT api/camaras` con `cuentaProduccionOficial = true` | **400** "La cámara cuenta PALLETS con el método de mangas (PASOS): esa combinación no está validada; no se puede marcar como producción oficial hasta validarla contra un conteo manual (…)". Sin el tilde de oficial se guarda igual (y la respuesta trae `avisoMagnitud`). |
| **Cámara que YA era oficial** con esa combinación (dato existente) | **No se rompe**: se puede seguir editando con el tilde y la misma magnitud y método; la pantalla y `avisoMagnitud` avisan que hay que validarla. Si se le saca el tilde, o se le cambia la magnitud o el método, no se le puede volver a poner hasta validarla. |
| **Web** Maestros → Cámaras | Bajo "Qué cuenta": aviso "Con este método, <magnitud> se cuenta con el algoritmo de mangas (pulsos en una zona). No está validado: probalo contra un conteo manual antes de usarla como producción oficial." y el tilde *Cuenta la producción oficial* **deshabilitado con el motivo**. En la lista, la insignia *Sin validar*. El criterio sale de la API (`GET api/camaras/combinaciones`), no está repetido en la Web. |
| **Servicio de conteo** (`GET api/camaras/configuracion`) | **Sin cambios**: sigue recibiendo y contando todas las cámaras habilitadas, validadas o no. |

### 13.3 Cómo validar una cámara nueva (o la 08)

1. Calibrar la zona (sección 12.3/12.6) mirando un clip de la cámara.
2. Contar **a mano** un período representativo (mínimo 15-30 min en marcha normal, mejor en dos turnos distintos) y, en
   paralelo, el conteo de la cámara del mismo período (`vivo --camara X --segundos N`, o `procesar` sobre el clip grabado,
   o los minutos de *Paradas y producción (cámara)*).
3. Diferencia **±2 %** o menos: validada. Si no, ajustar umbrales (sección 10.1, paso 4) y repetir.
4. Dejar el resultado escrito (fecha, cámara, minutos, conteo manual vs cámara) en la tarea.
5. **Habilitarla** en el appsettings de la API del servidor (`C:\PSAG\Mantenimiento\Api\appsettings.Production.json`),
   escribiendo la lista completa:

   ```json
   { "Camaras": { "CombinacionesValidadas": [ "PASOS:MANGAS", "CARRILES:ROLLOS", "PASOS:BOLSONES" ] } }
   ```

   (Las de video quedan aunque no se escriban: el appsettings se combina por posición y la API las suma siempre.)
   Reiniciar el servicio `PSAG_Mantenimiento_API` (el log de arranque muestra la lista efectiva). Recién ahí se le puede
   poner el tilde de producción oficial en Maestros → Cámaras.

**Paso de instalación de esta versión:** en producción `T2-CAM08` está como BOLSONES/PASOS y **ya le sacaron el tilde de
oficial**. Con esta versión **no se le puede volver a poner** hasta validarla (pasos 1-5). Si hubiera que volver a usarla
como oficial antes de validarla, la decisión es de Emiliano: agregar `PASOS:BOLSONES` en el appsettings (paso 5)
sabiendo que no está validada.

## 14. Mínimo entre mangas por línea + producto (T-1217, script 49, 22/12/2026)

Pedido de Emiliano desde planta: el mínimo entre mangas (`Mangas:SegundosMinimosEntrePasos`, sección 8.1: dos pulsos más
juntos son la misma manga) era fijo por cámara, y en una misma línea hay productos con ritmos muy distintos. Ejemplo de
**Tango 3 (T3-CAM28, mínimo de la cámara 3 s)**:

| Producto | Ritmo | Segundos por manga | Con 3 s |
|---|---|---|---|
| Producto rápido | 55 mangas/min | ≈ 1,1 s | **se saltea**: cuenta ~1 de cada 3 |
| Maxirollo 200 | ≈ 19 mangas/min | ≈ 3,2 s | bien (justo) |

### 14.1 Regla

- El mínimo de la **cámara** queda como está (estructural: calibración de Maestros → Cámaras o appsettings del servicio,
  default 2,0 s).
- En **Maestros → Parámetros línea + producto** hay un campo **opcional** *Mínimo entre mangas (s)*
  (`PRD_ParametrosLineaProducto.SegundosMinimosEntreMangas`, DECIMAL(4,2) NULL; 0,1 a 60 s, mismo rango que la cámara).
- Si la línea + producto **que está corriendo** tiene valor (no vacío y ≠ 0) la cámara usa **ése**; vacío o 0 → el de la cámara.
  Una sola regla (`Domain/Services/MinimoEntreMangasReglas`), compilada también en la Web y en el servicio.
- **Qué cámaras**: las de método `PASOS` que cuentan `MANGAS` de esa línea (si hay dos, las dos). Las de bolsones u otra
  magnitud, y las de carriles, siguen siempre con el suyo (decisión: el ritmo del parámetro es de mangas).
- **Qué producto corre**: el tramo de producto **vigente** (no anulado, sin `Hasta`) del turno **ABIERTO** de la línea, y su
  parámetro línea + producto **vigente hoy** (no el snapshot del tramo: una corrección rige enseguida). Sin turno abierto,
  sin producto o sin parámetro vigente → el de la cámara. **Sin snapshot** en `PRD_TurnosProduccionProductos`: es un valor de
  operación del servicio, no un dato histórico de indicadores.
- **Valores por línea + producto: "a definir"**. El script 49 no carga ninguno (todos NULL = igual que hoy). Se cargan desde
  la pantalla cuando se definan.

### 14.2 Avisos (sólo avisos, no bloquean)

Con el ritmo del producto (segundos por manga = minutos del turno × 60 ÷ mangas objetivo por turno, la base de la velocidad
esperada de T-1216), en el formulario, en vivo:

- mínimo **> 80 %** del intervalo → "con este mínimo se pueden saltear mangas" (también con el de la cámara si el campo está
  vacío: producto rápido de Tango 3 con 3 s → aviso);
- mínimo **< 25 %** del intervalo → "puede contar dos veces la misma manga" (cada manga da un pulso al entrar y otro al salir).

El ritmo sale del objetivo promedio del turno (incluye paradas): el ritmo en marcha es más rápido, así que el aviso de
"saltear" es conservador. Ejemplo: 26.400 mangas en 480 min = 1,09 s; con 1,0 s avisa (92 %); 0,8 s no avisa (73 %).

### 14.3 Cómo llega al servicio y con qué demora

| Camino | Qué trae | Cada cuánto |
|---|---|---|
| `GET api/camaras/configuracion` (ya existía) | por cámara, además: `SegundosMinimosEntreMangasProducto` (null = el de la cámara), `OrigenMinimoEntreMangas` (`PRODUCTO`/`CAMARA`; null = la cámara no lo toma) y `ProductoMinimoEntreMangas` | `Api:MinutosRefrescoConfiguracion` (5 min) |
| `GET api/camaras/configuracion/minimos-mangas` (nuevo, misma clave de ingesta) | sólo `Codigo`, `SegundosProducto`, `Origen`, `Producto` de las cámaras de pasos de MANGAS habilitadas. No descifra claves ni arma la configuración: cámaras habilitadas, turnos abiertos y parámetros (consultas chicas) | `Api:SegundosRefrescoMinimoEntreMangas` (**60 s**, mínimo 15; 0 = sólo con el refresco completo) |

- **Demora**: después de un cambio de producto (o de cargar el valor en Maestros), **hasta ~1 min**.
- **En caliente**: el valor **no** forma parte de la configuración de la cámara (no entra en la huella): cambiarlo **no
  reinicia la cámara**, no corta el video ni pierde la ventana en curso. El procesador lee el mínimo en cada pulso: rige desde
  la próxima manga. Si la cámara se reinicia por otro motivo, arranca con el valor vigente.
- **Log** de cada cambio: `T3-CAM28: mínimo entre mangas 3,0 → 1,0 s (producto X)`, o `… 1,0 → 3,0 s (el de la cámara;
  producto Y sin mínimo propio)`. La línea de *configuración efectiva* del arranque termina con
  `mínimo entre mangas 1,0 s (del producto X; cámara 3,0 s)` o `3,0 s (de la cámara)`.
- **API caída**: se queda con el último valor conocido (el endpoint liviano no toca nada si falla; el refresco completo sólo
  aplica una lista nueva). Con una **API anterior** (sin el endpoint) el servicio lo avisa una vez y sigue como antes.
- **Algoritmo**: sin cambios (histéresis 15/4, sección 8.1); sólo cambia el valor del mínimo.

### 14.4 Pantallas

- **Maestros → Parámetros línea + producto**: campo *Mínimo entre mangas (s)* con la ayuda "Vacío o 0 = usa el de la cámara:
  3,0 s (T3-CAM28)" (la cámara de mangas de la línea: la oficial, si no la habilitada; `GET api/parametros-linea-producto/minimos-camara`),
  el aviso en vivo de 14.2 y la columna *Mín. entre mangas* en el listado ("1,0 s" o "cámara (3,0 s)").
- **Maestros → Cámaras** (calibración, pasos): texto informativo "en una cámara de mangas, el producto puede pisar este mínimo
  (Parámetros línea + producto)".

### 14.5 Instalación

Reinstalar **script 49 + API + Web + PSAG_ConteoCamara** (en ese orden). El 49 es idempotente, sin funciones de Enterprise, y
se puede correr con la API andando (la anterior no conoce la columna). Deshace: `49_t1217_minimo_entre_mangas_rollback.sql`
(lista antes los valores que se pierden). El `appsettings.json` del servicio trae `Api:SegundosRefrescoMinimoEntreMangas: 60`;
si el del servidor no lo tiene, vale 60 igual.

## 15. Renombrar una cámara (T-1218, 22/12/2026)

Caso de producción: **T3-CAM28 → T3-CAM29** (CamaraId 4). Pasaban dos cosas:

1. **La vista en vivo dejaba de andar.** `VistasEnVivo` guardaba el código al empezar a mirar y no lo actualizaba; el
   servicio recibía de la base el código nuevo y posteaba `vivo/T3-CAM29`, que la API no reconocía (400 `NADIE_MIRA`).
   Mientras alguien siguiera mirando (consulta cada 1 s, F5 incluido) la vista vieja no vencía.
   **Arreglo**: la vista es por `CamaraId`; cada vez que el servicio pide la lista (`GET .../vivo`, cada 2 s) la API le
   pone el código actual de la base y sigue aceptando el anterior (un envío en vuelo no se pierde). Además una vista
   vencida ya no cuenta como "mirada" aunque nadie la haya limpiado todavía (antes se volvía a armar sin código).
2. **Minutos perdidos.** Hasta el próximo refresco de la configuración (`Api:MinutosRefrescoConfiguracion`, 5 min) el
   servicio sigue corriendo la cámara con el código viejo y la API rechaza sus lotes (400 "No existe la cámara"). Como
   todos vuelven con el mismo motivo, no se apartan a `rechazados\`: quedan en `pendientes\T3-CAM28\lote-*.json`. Al
   refrescar, la cámara vieja se detiene (su minuto en curso va a `pendientes\T3-CAM28\minuto-en-curso.json`) y arranca
   la nueva con **otra carpeta** (`pendientes\T3-CAM29`, sección 8.4): los lotes viejos quedaban huérfanos.
   **Arreglo**: la API manda `camaraId` en `api/camaras/configuracion`; el servicio reconoce que es la misma cámara con
   otro código y, antes de arrancarla, **mueve** a la carpeta nueva sus `lote-*.json` (y los de `rechazados\`) con
   `"camara"` = código nuevo, y el `minuto-en-curso.json` (lo completa la cámara nueva). Se reenvían solos.
   **No duplica**: la ingesta es idempotente por cámara + minuto + carril y por identificador de parada (los
   identificadores de parada no se reescriben). Con una API anterior (sin `camaraId`) se comporta como antes.

Si la cámara tenía calibración **local** (`ConteoCamara:Camaras` del `appsettings.local.json`) con `"Camara": "T3-CAM28"`,
al renombrar esa entrada deja de aplicarse (se busca por código): cambiá también el código ahí. Recuperación manual de un
renombre con la versión anterior: `deploy/T-1218_DEPLOY.md`.

## 16. Tablero más cerca del tiempo real: conteo provisional (T-1218, 22/12/2026)

### 16.1 De dónde salen los ~85 s (medidos en prod: el minuto llega a la base ~85 s después)

Un minuto M (de M a M+60) llega a `CAM_ConteosMinuto` a M + **60** (el minuto mismo) + **6** (el vigilante de video
retiene los últimos `Vigilancia:SegundosCongelado` = 6 s de cuadros antes de analizarlos, para descartar imagen congelada)
+ **0..10** (la ventana de análisis de 10 s que cruza el fin del minuto tiene que cerrarse) + **0..30** (próximo envío,
`Api:SegundosEntreEnvios`) + ~0,1 (ingesta). Total **66 a 106 s, 86 s en promedio**. Como 10 y 30 dividen a 60, las fases
quedan fijas desde que arranca la cámara: **cada cámara tiene un atraso constante** (la 10: 71 s) y cambia sólo al
reiniciarse. Después: aviso por SignalR → la Web espera 1 s (antes 2) para juntar avisos → pide el tablero (< 1 s).
Reproducido con la cadena real en `LatenciaTableroTests` (66 / 84 / 102 s en la grilla de fases del test).

El retraso propio del video (buffer del grabador, RTSP, decodificación de ffmpeg) **no se ve en esos números**: los
cuadros se fechan con el reloj del servidor al llegar (`RelojCuadros`). No se puede bajar desde la app; se mide filmando
un reloj con la cámara y comparando con la hora del cuadro (típico 1-3 s en Hikvision por RTSP).

### 16.2 El provisional

Cada `Api:SegundosEntreParciales` (P; **0 = apagado**, el default) el servicio manda a `POST api/conteo-camara/parcial`
lo que contó y todavía no está en la base: los minutos cerrados que esperan el próximo lote (o su confirmación) y el
minuto en curso (ventanas cerradas + la ventana abierta, manga por manga). La foto se saca en el hilo del análisis y la
manda otro hilo (un POST lento no frena el video); si falla, no se reintenta ni se guarda (el siguiente lo reemplaza).

- La API lo guarda **en memoria** (`ParcialesConteo`, como la vista en vivo): **ninguna fila nueva**, nada en disco.
  Vence a los 90 s sin renovarse. Avisa por SignalR sólo al turno **abierto** de la línea.
- El tablero de un turno **abierto** suma el provisional a la **cantidad** (mangas real, eficiencia, mangas por hora) en
  los minutos que todavía no están en la base. Un minuto que ya está en la base **gana siempre**: no hay doble conteo y,
  cuando llega el cerrado, los totales son exactamente los mismos con y sin provisional.
- **No cambia**: la velocidad (rangos de 3 min de los minutos cerrados, T-1115), la producción oficial (filas al cerrar
  tramo, B1), los minutos guardados ni nada de un turno cerrado.
- Web: sólo el turno abierto se sigue en línea; los avisos se juntan como tope de 1 recarga por segundo. Un turno cerrado
  no se refresca (gerencial: nunca; tablero del operador o de la línea: sólo cada 60 s para encontrar el turno nuevo).

**Latencia esperada** con P = 2: lo contado hasta hace ~6 s (vigilante) aparece en ≤ P + 1 s (agrupar) + la recarga
(< 1 s): **~8-9 s** detrás del video en vez de 66-106 s. El piso son los 6 s del vigilante: bajar
`Vigilancia:SegundosCongelado` (p. ej. a 3) lo achica, pero una imagen congelada de menos de ese tiempo se analizaría como
real. **1 s no es posible** con esta arquitectura sin sacar esa protección.

**Carga** (por cámara con P = 2): 0,5 POST/s de ~0,3-1 KB, sin escrituras en la base (cámara y turno en caché de 60 y 20
s). Por cada tablero abierto en un turno abierto: hasta 1 recarga cada P s (hoy 1 cada 30 s); cada recarga son las mismas
consultas de hoy (~20, livianas). Con 5 tablets: ~2,5 recargas/s. En el servicio, la foto del minuto en curso es copiar
un diccionario chico: CPU despreciable frente a decodificar video.
