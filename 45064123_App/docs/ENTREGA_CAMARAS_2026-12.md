# Entrega: cámaras configurables desde Maestros (reunión 01/12/2026)

Resumen de lo pedido en la reunión del 01/12/2026, lo que ya está en `main` y lo que falta para que ande en
producción. El detalle técnico está en [CONTEO_CAMARA.md §12](CONTEO_CAMARA.md).

## Lo pedido y su estado (03/12/2026)

| Pedido | Estado |
|---|---|
| Configurar cámaras sin programar (conexión, endpoint, calibración) desde Maestros | Hecho (scripts 46 y 47) |
| Funciones combinables por cámara: detecta paradas, cuenta, controla calidad | Hecho |
| Conteo de mangas, bolsones o paquetes | Configurable; probado sólo con la cámara 10 (mangas) |
| Calidad como lista desplegable, un modelo por opción | Hecho (2 modelos cargados en EN_DESARROLLO) |
| Respetar el nombre de las tablas | Hecho (prefijo `CAM_`) |
| Calibrar mirando el video, con cajas | Hecho (clip del grabador + zonas arrastrables) |
| Ver la cámara en vivo | Hecho (1 foto/s, efímero, sin guardar nada) |
| Cámara 8 no cuenta bolsones | Diagnosticado: no está en el Maestro y nunca se calibró |
| Landing Lens | Investigado; falta pasárselo a Emiliano |
| Primer modelo de calidad, activar cámara 7, 3 cámaras andando | Pendiente (después de instalar) |

## Commits en main

`8fec3f1` → `64aec21` → `6cde3cb` → `975da12` → `f1fc8ae` → `73c1dbb` → `8c7f1fb`

Tests al cierre: Domain 575, Application 22, Web 273, ConteoCamara 180, Integration 526, todos en verde.

## Instalación (con Emiliano)

1. Probar `database/46_camaras_configurables.sql` en un SQL Server de prueba (en desarrollo sólo se probó con SQLite).
2. Con la API detenida: correr los scripts 46 y 47 en producción (tienen rollback).
3. Publicar API, Web y el servicio `PSAG_ConteoCamara` (el ffmpeg del paquete tiene que tener `libx264`;
   `Empaquetar-ConteoCamara.ps1` lo verifica).
4. En la API, `Camaras:CarpetaClips` = `C:\PSAG\Mantenimiento\ClipsCamaras` con permiso de escritura del app pool.
5. Maestros → Cámaras → Grabadores: cargar el grabador con el **nombre** del archivo de credenciales que ya usa el
   servicio (verificarlo en el servidor; la clave nunca va a la web ni a la base).
6. Verificar en el servidor que el clip **de la grabación** baje (la ruta `/Streaming/tracks/...` no se pudo probar
   desde la VPN porque el puerto 554 está cerrado).
7. Dar de alta la cámara 8 (bolsones) y calibrarla con un clip de la línea andando.

## Después

- Activar la cámara 7 y grabar bolsones buenos y malos para el primer modelo de calidad
  (falta un paquete en el bolsón).
- Llegar a 3 cámaras andando con funciones distintas (10: paradas + mangas, 8: bolsones, 7: calidad).
