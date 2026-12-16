# T-1150 · Deploy en producción (grabadores con host, credenciales y tipo propios)

Para Emiliano. Servidor de la app **2k22recimgProd (172.16.18.52)**; base **SQL Server** `PSAG_Mantenimiento` (PSAG-SQL 172.16.12.189).
Rama `agente-psag-conv/T-1150` (sale de main + **T-1118 ya incluida**: código de catálogos generado en la API; no hace falta
desplegar T-1118 aparte, y su deploy no tiene scripts).

> Probado en SQL Server de TEST (`PSAG_Mantenimiento_TEST`, armada con los scripts 02-08, 17, 18, 11, 12, 19-48) y en SQLite:
> suite completa en verde; el 48 corrido varias veces, rollback dos veces y vuelta a aplicar.

## 0. Qué cambia

Diagnóstico (T-789): el servicio de conteo usaba un único `nvr.env` (el del .67) y rechazaba los grabadores con otro host,
así que no andaban **Tango 3 (172.16.19.212)** ni **Tango 1 (172.16.9.68)**. La red está bien (RTSP 554 responde en los tres).

| Orden | Qué | Detalle |
|---|---|---|
| 1 | `database/48_t1150_grabadores_credenciales.sql` | `CAM_Grabadores`: `Tipo` (NVR/DVR), `Usuario`, `ClaveCifrada`, `PlantillaRutaRtsp`; `Credencial` (archivo) pasa a opcional. Deshace: `48_…_rollback.sql` |
| 2 | API | Guarda la clave **cifrada** (Data Protection); la Web nunca la recibe; el servicio la recibe por `api/camaras/configuracion` (clave de ingesta) |
| 3 | Web | Maestros → Cámaras → Grabadores: tipo, host/IP, puerto, usuario, clave (sólo escritura), plantilla y archivo (avanzado) |
| 4 | Servicio `PSAG_ConteoCamara` | Usa el usuario y la clave de cada grabador (Maestros). El `.env` queda de respaldo y **sólo con su propio host** (`NVR=` igual al host del grabador): la clave de un archivo nunca va a otra IP |

- Si un grabador **no** tiene usuario y clave en Maestros, el servicio sigue con su archivo `.env` como hoy (el .67 no se toca).
- Detalle técnico: `docs/CONTEO_CAMARA.md` 12.9.

## 1. Backup y script 48 (con la API detenida)

```powershell
$app = "C:\PSAG_Converting\45064123_App"   # ajustar
$srv = "172.16.12.189"                      # PSAG-SQL (o la instancia real)
$f   = Get-Date -Format yyyyMMdd_HHmm
$log = "C:\Backups\T1150_$f"; New-Item -ItemType Directory $log | Out-Null
Stop-Service PSAG_Mantenimiento_API
sqlcmd -S $srv -E -b -Q "BACKUP DATABASE [PSAG_Mantenimiento] TO DISK = N'C:\Backups\PSAG_Mantenimiento_antes_T1150_$f.bak' WITH INIT, CHECKSUM, COPY_ONLY, STATS = 10"
cd $app\database
sqlcmd -S $srv -d PSAG_Mantenimiento -C -I -b -f 65001 -i 48_t1150_grabadores_credenciales.sql -o "$log\48.txt"
Get-Content "$log\48.txt"
```

Tiene que terminar con la lista de grabadores (Tipo = NVR, `ClaveCargada` = no). Si da error, **no seguir**: mandame el `48.txt`.
(El backup va a la carpeta del servidor SQL: si `C:\Backups` no existe allá, usar la carpeta de backups habitual.)

## 2. Carpeta de llaves de Data Protection (una sola vez)

La API cifra las claves con llaves que guarda en esta carpeta (en Windows, además protegidas con DPAPI de la máquina).
Sólo tiene que poder entrar la cuenta del servicio de la API (NSSM, **LocalSystem**) y los administradores:

```powershell
$dp = "C:\PSAG\secretos\dataprotection"
New-Item -ItemType Directory -Force $dp | Out-Null
# Sin herencia; SYSTEM (S-1-5-18) y Administradores (S-1-5-32-544) con control total. Nadie más.
icacls $dp /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F"
icacls $dp
```

- Es la carpeta por defecto. Si se quiere otra, en `Api\appsettings.Production.json`:
  `"DataProtection": { "CarpetaLlaves": "D:\\otra\\carpeta" }`.
- Si la API corre con otra cuenta (no LocalSystem), darle permiso a esa cuenta en lugar de SYSTEM.
- **Incluir la carpeta en el backup del servidor de la app.** Si se pierde, las claves guardadas no se pueden descifrar y
  hay que volver a cargarlas en Maestros (el servicio avisa con SIN_CONFIGURACION; no se cae a otra clave).
- Ese backup sirve **sólo en el mismo servidor y la misma instalación de Windows** (las llaves están protegidas con DPAPI
  de la máquina). Si se reinstala o se migra el servidor, hay que volver a cargar las claves en Maestros.

## 3. Publicar API + Web y actualizar el servicio de conteo

```powershell
cd $app
.\deploy\02-Publicar-Aplicacion.ps1 -OutputPath "C:\PSAG\Mantenimiento"
# Como siempre, el 02 regenera Api\appsettings.Production.json: volver a poner lo propio del servidor
# (Calidad:ClaveIngesta, cadena de conexión, etc.).
Start-Service PSAG_Mantenimiento_API
```

`/health` → `Healthy`. En el log de la API: `Claves de grabadores: llaves de Data Protection en C:\PSAG\secretos\dataprotection`.

Servicio de conteo (paquete de `deploy\Empaquetar-ConteoCamara.ps1`, copiado al servidor):

```powershell
cd <carpeta del paquete del servicio>
.\06-Instalar-ConteoCamara.ps1 -SoloActualizar    # binarios nuevos, misma configuración; reinicia el servicio
```

## 4. Cargar Tango 1 y Tango 3 en Maestros

Maestros → Cámaras → **Grabadores** (como administrador):

Verificado el 16/12/2026 por VPN: los dos son **DVR Hikvision DS-7332HQHI-K4** (32 canales analógicos) y el **usuario de
sistema del servicio** (el mismo del `nvr.env` del servidor) ya tiene acceso: canal 28 "Futura 1" en el .68 y canal 29
"Linea Andromeda" en el .212 (sólo esas cámaras; las demás devuelven 401). **El número de canal es el número de cámara.**

1. **Tango 1**: *Nuevo grabador* (o editar el que exista) → Tipo **DVR analógico**, Host `172.16.9.68`, puerto 554,
   **usuario y clave** del sistema (los mismos del `nvr.env` del servidor). Plantilla: vacía (Hikvision,
   `/Streaming/Channels/{canal}01`). Guardar: la tabla muestra *Clave cargada*.
2. **Tango 3**: igual, Tipo **DVR analógico**, Host `172.16.19.212`.
3. Editar cada cámara: elegir su grabador y el **canal** (28 en Tango 1, 29 en Tango 3). La pantalla muestra la ruta que
   va a usar el servicio (`/Streaming/Channels/2801` y `/2901`). Probar con *En vivo* antes de habilitar el conteo y
   calibrar las zonas (los encuadres no son los de Tango 2).
4. El grabador de planta (.67) puede quedar como está (archivo `nvr.env`) o cargarle usuario y clave también.

## 5. Verificar

1. **En vivo**: en *Editar cámara → Calibrar desde acá → En vivo* de una cámara de T3 y una de T1: llega una foto por segundo.
2. Log del servicio (`C:\PSAG\ConteoCamara\logs\conteo.log`): `Cámara … iniciada: … NVR 172.16.19.212 …` (y lo mismo con el .68);
   para las ya habilitadas, `cambió su configuración en Maestros → Cámaras; se reinicia`. No tiene que aparecer
   `no es el del archivo de credenciales`.
3. La clave no aparece en ningún lado:
   ```powershell
   sqlcmd -S $srv -d PSAG_Mantenimiento -C -I -b -Q "SELECT Codigo, Tipo, Host, PuertoRtsp, Credencial, Usuario, CASE WHEN ClaveCifrada IS NULL THEN 'no' ELSE 'si' END AS ClaveCargada, PlantillaRutaRtsp FROM mnt.CAM_Grabadores"
   ```
   (la columna `ClaveCifrada` tiene un texto largo cifrado, no la clave).
4. Si una cámara alerta **SIN_CONFIGURACION** "no pudo descifrar la clave": la API no tiene acceso a la carpeta de llaves
   (paso 2) o la carpeta cambió. Corregir permisos y, si hace falta, volver a cargar la clave en Maestros.

## Destrabe inmediato SIN deploy (alternativa, con la versión actual)

Si hace falta ver T1/T3 antes de este deploy y producción ya tiene el script 46 (Maestros → Cámaras → Grabadores), esa
versión ya permite un archivo por grabador; lo que falla es que todos apuntan al `nvr.env` del .67. Con IT, en el servidor
de la app (donde corre `PSAG_ConteoCamara`):

1. Crear `C:\PSAG\secretos\t3.env` y `C:\PSAG\secretos\t1.env` (mismos permisos que `nvr.env`), cada uno con **su** host:
   ```
   NVR=172.16.19.212          (en t1.env: NVR=172.16.9.68)
   NVR_USER=<usuario del grabador>
   NVR_PASS=<clave del grabador>
   ```
2. Maestros → Cámaras → Grabadores: en el grabador de T3, Credencial = `t3`; en el de T1, `t1` (y el host de cada uno igual
   al `NVR=` de su archivo).
3. En hasta 5 minutos el servicio toma la configuración y reinicia esas cámaras.

Después de este deploy esos archivos siguen sirviendo de respaldo (con la misma regla: el `NVR=` tiene que ser el host
del grabador). Cuando se carguen usuario y clave en Maestros se pueden borrar.

## Volver atrás

1. `Stop-Service PSAG_Mantenimiento_API`.
2. Si algún grabador quedó **sólo** con usuario y clave en Maestros (sin archivo), crearle antes su `.env` (ver destrabe):
   el rollback le pone `Credencial = nvr`.
3. `sqlcmd -S $srv -d PSAG_Mantenimiento -C -I -b -f 65001 -i 48_t1150_grabadores_credenciales_rollback.sql -o "$log\rollback48.txt"`
   (lista lo que se pierde, sin claves; saca sólo las columnas nuevas; no borra grabadores).
4. Publicar la API y la Web anteriores y reinstalar el servicio anterior (`06-Instalar-ConteoCamara.ps1 -SoloActualizar` desde
   el paquete anterior).
5. La carpeta de llaves puede quedar (no la usa la versión anterior). Último recurso: restore del backup del paso 1.
