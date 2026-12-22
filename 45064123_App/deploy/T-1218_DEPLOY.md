# T-1218 · Renombrar una cámara sin perder minutos ni la vista en vivo

Para Emiliano. Servidor **2k22recimgProd (172.16.18.52)**. Rama `agente-psag-conv/T-1218` (sale de T-1217 = T-1143 + T-1216 + T-1217).
Detalle técnico: `docs/CONTEO_CAMARA.md` sección 15.

## A. Recuperación de HOY (T3-CAM28 → T3-CAM29), sin instalar nada

### A.1 Vista en vivo

1. Cerrá **todas** las pestañas y pantallas que tengan abierto *En vivo* de esa cámara (de todos los usuarios y PCs).
2. Esperá **30 s** (la vista vence a los 15 s sin consultas).
3. Volvé a abrir *En vivo*: la API lee la cámara de la base y toma el código nuevo.
4. Si no se puede cerrar todo (alguien lo dejó abierto en otra PC): reiniciá el servicio de la API
   (`Restart-Service PSAG_Mantenimiento_API`); la vista se pierde y se arma de nuevo al primer segundo.

### A.2 Minutos 12:18 y 12:19 (lotes con el código viejo)

Dónde quedaron: en la carpeta de pendientes de la cámara vieja, **`C:\PSAG\ConteoCamara\pendientes\T3-CAM28\lote-*.json`**
(no en `rechazados\`: todos volvieron con el mismo motivo, así que el servicio no los aparta). Puede haber también un
`minuto-en-curso.json` (el minuto a medias cuando se detuvo la cámara vieja). Formato: JSON en una línea,
`{"camara":"T3-CAM28","minutos":[{"minuto":"2026-12-22T12:18:00-03:00","carril":1,"cantidad":...}],"paradas":[...],...}`.

En PowerShell (como administrador) en el .52:

```powershell
$p = "C:\PSAG\ConteoCamara\pendientes"
# 1. Ver qué hay con el código viejo (en cualquier subcarpeta, también rechazados\)
Get-ChildItem $p -Recurse -Filter "lote-*.json" | Select-String '"camara":"T3-CAM28"' -List | Select-Object Path
Get-ChildItem "$p\T3-CAM28" -ErrorAction SilentlyContinue
# 2. Copia de resguardo
Copy-Item "$p\T3-CAM28" "$p\..\T3-CAM28_resguardo_$(Get-Date -Format yyyyMMdd_HHmm)" -Recurse
# 3. Reinyectar: cambiar SÓLO "camara" al código nuevo y moverlos a la carpeta que usa hoy la cámara
$dest = "$p\T3-CAM29"
New-Item -ItemType Directory $dest -Force | Out-Null
Get-ChildItem $p -Recurse -Filter "lote-*.json" | Where-Object { $_.DirectoryName -ne $dest } |
  Where-Object { [IO.File]::ReadAllText($_.FullName) -match '"camara":"T3-CAM28"' } | ForEach-Object {
    $txt = [IO.File]::ReadAllText($_.FullName) -replace '"camara":"T3-CAM28"', '"camara":"T3-CAM29"'
    $tmp = Join-Path $dest ($_.Name + ".tmp")
    [IO.File]::WriteAllText($tmp, $txt, (New-Object Text.UTF8Encoding $false))
    Move-Item $tmp (Join-Path $dest $_.Name) -Force
    Remove-Item $_.FullName
  }
# 4. (Opcional) el minuto a medias: como lote, sólo entra si ese minuto no llegó por la cámara nueva
if (Test-Path "$p\T3-CAM28\minuto-en-curso.json") {
  $min = [IO.File]::ReadAllText("$p\T3-CAM28\minuto-en-curso.json")
  $nombre = "lote-" + (Get-Date).ToUniversalTime().ToString("yyyyMMddHHmmssfff") + "-recuperado-t1218.json"
  [IO.File]::WriteAllText((Join-Path $dest $nombre), '{"camara":"T3-CAM29","minutos":' + $min + ',"paradas":[],"paradasEnCurso":[],"alertas":[]}', (New-Object Text.UTF8Encoding $false))
  Move-Item "$p\T3-CAM28\minuto-en-curso.json" "$p\T3-CAM28\minuto-en-curso.json.reinyectado"
}
# 5. En <= 30 s el servicio los manda (no hace falta reiniciarlo). Verificar que la carpeta se vacía:
Start-Sleep 40; Get-ChildItem $dest -Filter "lote-*.json"
Select-String -Path C:\PSAG\ConteoCamara\logs\conteo.log -Pattern "rechaz" | Select-Object -Last 5
```

- Se lee y escribe con `[IO.File]` (UTF-8 sin BOM, como los escribe el servicio): `Get-Content` de PowerShell 5.1 rompería
  los acentos de las alertas.
- Se cambia **sólo** `"camara"` (el texto exacto `"camara":"T3-CAM28"`); los identificadores de parada
  (`"identificadorExterno":"T3-CAM28-…"`) quedan como están: son únicos, la API no necesita que lleven el código nuevo.
- Los nombres `lote-<hora UTC>` se conservan: son más viejos que los de la cámara nueva y salen primero.
- **No duplica**: la API guarda cada minuto una sola vez por cámara + minuto + carril (`CAM_ConteosMinuto`) y cada parada
  por su identificador; lo que ya estaba vuelve como "duplicado" y se ignora (probado en
  `ConteoCamaraServiceTests.Renombrar_LoteConCodigoViejo_SeRechaza_YReinyectadoConElNuevoEntraSinDuplicar`).
- Si un lote vuelve a rechazarse (ver el log), no lo borres: mandame el mensaje.
- Si `appsettings.local.json` tiene una entrada `"Camara": "T3-CAM28"` en `ConteoCamara:Camaras`, cambiala a `T3-CAM29`
  (si no, esa calibración local ya no se aplica) y reiniciá `PSAG_ConteoCamara`.

## B. Qué se instala

**API + Web + servicio `PSAG_ConteoCamara`**, en ese orden. **Sin scripts SQL.**

- API: vista en vivo por CamaraId; `camaraId` en `api/camaras/configuracion`; `POST api/conteo-camara/parcial` y el
  provisional en el tablero del turno abierto.
- Web: el tablero sigue en línea sólo el turno abierto y junta los avisos como tope de 1 recarga/s.
- Servicio: mueve los lotes al renombrar una cámara; manda el provisional si se activa (abajo).
- Un servicio nuevo con una API vieja sigue andando (el parcial devuelve 404 y se ignora; sin `camaraId` no mueve lotes);
  una API nueva con el servicio viejo también.

## C. Activar el tablero casi en tiempo real (después de instalar)

Viene **apagado** (`SegundosEntreParciales: 0`). Para activarlo, en `C:\PSAG\ConteoCamara\appsettings.local.json`
(el instalador lo conserva), dentro de `"ConteoCamara"` → `"Api"`:

```json
{ "ConteoCamara": { "Api": { "SegundosEntreParciales": 2 } } }
```

(si el archivo ya tiene `"ConteoCamara"` o `"Api"`, agregá sólo la clave). Reiniciá `PSAG_ConteoCamara`. Con 2 s el
tablero va ~8-9 s detrás del video (antes 66-106 s). Para apagarlo: 0 y reiniciar. Detalle, carga y límites:
`docs/CONTEO_CAMARA.md` sección 16.
