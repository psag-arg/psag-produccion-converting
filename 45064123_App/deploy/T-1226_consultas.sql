/* =====================================================================================================================
   T-1226 · Consultas de SOLO LECTURA (sólo SELECT) para producción: detenciones de cámara que no se cerraron aunque
   la parada ya terminó (desde el 21/12/2026: 74 casos, 38 Tango 1, 22 Tango 2, 14 Tango 3).

   No escriben nada (ni tablas temporales). Correr en PSAG_Mantenimiento (PSAG-SQL 172.16.12.189) con un usuario de
   lectura, en SSMS o con sqlcmd:
     sqlcmd -S 172.16.12.189 -d PSAG_Mantenimiento -E -i T-1226_consultas.sql -o T-1226_resultado.txt -W -s ";"

   Qué distingue cada una:
     1. Detalle de cada detención abierta con su parada (por IdentificadorParadaCamara): ¿existe la parada? ¿FinIncierto?
        ¿mismo inicio? ¿segundos sin señal o alertas cerca del fin? → columna Diagnostico.
           H1_FIN_INCIERTO            la parada terminó con fin incierto: la API mandaba arranque null (causa principal).
           DECLARADA_ANTES_DEL_CIERRE el operario la declaró mientras seguía parada: el cierre no se aplicaba.
           SIN_PARADA_CON_ESE_ID      ninguna parada de CAM_Paradas tiene ese id: sigue en curso o H2 (id distinto).
           OTRA                       parada cerrada, fin cierto, pendiente: no la explica ninguna de las anteriores.
     2. Resumen por línea y diagnóstico (para comparar con los 74).
     3. Paradas cerradas que superan el umbral y no tienen detención cerrada (o no tienen detención).
     4. Detenciones cuyo id no tiene parada, con la parada más cercana de la misma cámara (pista de H2).
     5. Dos detenciones de cámara (no continuaciones) que se superponen en la misma cámara (síntoma de H2).
     6. (28/12, segunda causa) FIN CIERTO sin declarar: cada parte que se ve más larga que su parada, incluidas las que sí
        tienen arranque (cortadas en el cambio de turno) → Diagnostico LLEGO_TARDE_DESPUES_DEL_CORTE / CERRADA_BAJO_UMBRAL /
        PARADA_GUARDADA_SIN_CIERRE / OTRA.
   Las horas se muestran en hora de la planta (-03:00).
   ===================================================================================================================== */

SET NOCOUNT ON;

DECLARE @Desde datetimeoffset(7) = '2026-12-21T00:00:00-03:00';   -- desde cuándo mirar (hora de parada)
DECLARE @MinutosAlrededor int = 3;                                -- ventana para buscar cortes de señal y alertas cerca del fin

/* ---------------------------------------------------------------------------------------------------------------------
   1. Detalle: detenciones de cámara sin arranque detectado ↔ su parada
   --------------------------------------------------------------------------------------------------------------------- */
WITH abiertas AS (
    SELECT d.DetencionId, d.Codigo, d.LineaId, d.CamaraId, d.EstadoActual, d.FechaHoraParada, d.FechaHoraArranque,
           d.MinutosEfectivos, d.DetencionAnteriorId, d.IdentificadorParadaCamara, d.TurnoProduccionId,
           LEFT(d.IdentificadorParadaCamara, CHARINDEX('#', d.IdentificadorParadaCamara + '#') - 1) AS Raiz
    FROM mnt.DET_Detenciones d
    WHERE d.OrigenRegistro = 'CAMARA' AND d.Eliminada = 0
      AND d.FechaHoraArranqueDetectada IS NULL
      AND d.IdentificadorParadaCamara IS NOT NULL
      AND d.FechaHoraParada >= @Desde
)
SELECT a.Codigo,
       l.Nombre                                            AS Linea,
       c.Codigo                                            AS Camara,
       a.EstadoActual,
       SWITCHOFFSET(a.FechaHoraParada, '-03:00')           AS ParadaDetencion,
       a.MinutosEfectivos,
       CASE WHEN a.DetencionAnteriorId IS NULL THEN 0 ELSE 1 END AS EsContinuacion,
       a.IdentificadorParadaCamara,
       p.ParadaCamaraId,
       SWITCHOFFSET(p.FechaHoraInicio, '-03:00')           AS InicioParada,
       SWITCHOFFSET(p.FechaHoraFin, '-03:00')              AS FinParada,
       CAST(p.DuracionSegundos / 60.0 AS decimal(8, 1))    AS MinutosParada,
       p.InicioIncierto,
       p.FinIncierto,
       SWITCHOFFSET(p.FechaHoraCreacion, '-03:00')         AS LlegoLaCerrada,
       CASE WHEN p.ParadaCamaraId IS NULL THEN NULL
            WHEN a.DetencionAnteriorId IS NOT NULL OR p.FechaHoraInicio = a.FechaHoraParada THEN 1 ELSE 0 END AS InicioIgual,
       CASE WHEN p.ParadaCamaraId IS NULL THEN 'SIN_PARADA_CON_ESE_ID'
            WHEN p.FinIncierto = 1 THEN 'H1_FIN_INCIERTO'
            WHEN a.EstadoActual <> 'PENDIENTE_JUSTIFICACION' THEN 'DECLARADA_ANTES_DEL_CIERRE'
            ELSE 'OTRA' END                                AS Diagnostico,
       -- Segundos sin señal en el minuto del arranque y alrededor del fin (-1 .. +@MinutosAlrededor min).
       (SELECT SUM(m.SegundosSinSenal) FROM mnt.CAM_ConteosMinuto m
         WHERE p.ParadaCamaraId IS NOT NULL AND m.CamaraId = p.CamaraId
           AND m.Minuto > DATEADD(minute, -1, p.FechaHoraFin) AND m.Minuto <= p.FechaHoraFin) AS SinSenalMinutoArranque,
       (SELECT SUM(m.SegundosSinSenal) FROM mnt.CAM_ConteosMinuto m
         WHERE p.ParadaCamaraId IS NOT NULL AND m.CamaraId = p.CamaraId
           AND m.Minuto >= DATEADD(minute, -1, p.FechaHoraFin) AND m.Minuto < DATEADD(minute, @MinutosAlrededor, p.FechaHoraFin)) AS SinSenalAlrededorDelFin,
       -- Minutos que FALTAN alrededor del fin (un re-anclado o un corte también puede dejar el minuto sin enviar).
       (@MinutosAlrededor + 1) - (SELECT COUNT(DISTINCT m.Minuto) FROM mnt.CAM_ConteosMinuto m
         WHERE p.ParadaCamaraId IS NOT NULL AND m.CamaraId = p.CamaraId
           AND m.Minuto >= DATEADD(minute, -1, p.FechaHoraFin) AND m.Minuto < DATEADD(minute, @MinutosAlrededor, p.FechaHoraFin)) AS MinutosFaltantesAlrededorDelFin,
       (SELECT COUNT(*) FROM mnt.CAM_Alertas al
         WHERE p.ParadaCamaraId IS NOT NULL AND al.CamaraId = p.CamaraId AND al.Tipo = 'CONGELADA'
           AND al.FechaHoraInicio <= DATEADD(minute, @MinutosAlrededor, p.FechaHoraFin)
           AND ISNULL(al.FechaHoraFin, SYSDATETIMEOFFSET()) >= DATEADD(minute, -@MinutosAlrededor, p.FechaHoraFin)) AS AlertasCongelada,
       (SELECT COUNT(*) FROM mnt.CAM_Alertas al
         WHERE p.ParadaCamaraId IS NOT NULL AND al.CamaraId = p.CamaraId AND al.Tipo = 'SIN_VIDEO'
           AND al.FechaHoraInicio <= DATEADD(minute, @MinutosAlrededor, p.FechaHoraFin)
           AND ISNULL(al.FechaHoraFin, SYSDATETIMEOFFSET()) >= DATEADD(minute, -@MinutosAlrededor, p.FechaHoraFin)) AS AlertasSinVideo
FROM abiertas a
JOIN mnt.ABM_Lineas l ON l.LineaId = a.LineaId
LEFT JOIN mnt.CAM_Camaras c ON c.CamaraId = a.CamaraId
LEFT JOIN mnt.CAM_Paradas p ON p.IdentificadorExterno = a.Raiz
ORDER BY l.Nombre, a.FechaHoraParada;

/* Lectura: H1_FIN_INCIERTO con SinSenal* = 0, MinutosFaltantes = 0 y sin alertas = corte por re-anclado del reloj de los
   cuadros (el grabador mandó a los saltos): buscar en el log del servicio ConteoCamara, a esa hora,
   "salto en la hora de los cuadros; se descarta la ventana en curso". */

/* ---------------------------------------------------------------------------------------------------------------------
   2. Resumen por línea y diagnóstico
   --------------------------------------------------------------------------------------------------------------------- */
WITH abiertas AS (
    SELECT d.LineaId, d.EstadoActual,
           LEFT(d.IdentificadorParadaCamara, CHARINDEX('#', d.IdentificadorParadaCamara + '#') - 1) AS Raiz
    FROM mnt.DET_Detenciones d
    WHERE d.OrigenRegistro = 'CAMARA' AND d.Eliminada = 0
      AND d.FechaHoraArranqueDetectada IS NULL
      AND d.IdentificadorParadaCamara IS NOT NULL
      AND d.FechaHoraParada >= @Desde
),
diagnostico AS (
    SELECT a.LineaId,
           CASE WHEN p.ParadaCamaraId IS NULL THEN 'SIN_PARADA_CON_ESE_ID'
                WHEN p.FinIncierto = 1 THEN 'H1_FIN_INCIERTO'
                WHEN a.EstadoActual <> 'PENDIENTE_JUSTIFICACION' THEN 'DECLARADA_ANTES_DEL_CIERRE'
                ELSE 'OTRA' END AS Diagnostico
    FROM abiertas a
    LEFT JOIN mnt.CAM_Paradas p ON p.IdentificadorExterno = a.Raiz
)
SELECT l.Nombre AS Linea, x.Diagnostico, COUNT(*) AS Detenciones
FROM diagnostico x
JOIN mnt.ABM_Lineas l ON l.LineaId = x.LineaId
GROUP BY l.Nombre, x.Diagnostico
ORDER BY l.Nombre, x.Diagnostico;

/* ---------------------------------------------------------------------------------------------------------------------
   3. Paradas cerradas que superan el umbral sin detención cerrada (la última parte sin arranque) o sin detención
   --------------------------------------------------------------------------------------------------------------------- */
SELECT c.Codigo                                            AS Camara,
       l.Nombre                                            AS Linea,
       p.IdentificadorExterno,
       SWITCHOFFSET(p.FechaHoraInicio, '-03:00')           AS InicioParada,
       SWITCHOFFSET(p.FechaHoraFin, '-03:00')              AS FinParada,
       CAST(p.DuracionSegundos / 60.0 AS decimal(8, 1))    AS MinutosParada,
       p.FinIncierto,
       c.CreaDetenciones,
       u.Codigo                                            AS UltimaParte,
       u.EstadoActual,
       CASE WHEN u.DetencionId IS NULL THEN 'SIN_DETENCION' ELSE 'DETENCION_ABIERTA' END AS Situacion
FROM mnt.CAM_Paradas p
JOIN mnt.CAM_Camaras c ON c.CamaraId = p.CamaraId
JOIN mnt.ABM_Lineas l ON l.LineaId = c.LineaId
OUTER APPLY (
    SELECT TOP (1) d.DetencionId, d.Codigo, d.EstadoActual, d.FechaHoraArranqueDetectada
    FROM mnt.DET_Detenciones d
    WHERE d.IdentificadorParadaCamara = p.IdentificadorExterno OR d.IdentificadorParadaCamara LIKE p.IdentificadorExterno + '#%'
    ORDER BY d.DetencionId DESC
) u
WHERE p.FechaHoraInicio >= @Desde
  AND (p.SuperaUmbral = 1 OR (p.SuperaUmbral IS NULL AND p.DuracionSegundos >= ISNULL(p.UmbralSegundos, 300)))
  AND (u.DetencionId IS NULL OR u.FechaHoraArranqueDetectada IS NULL)
ORDER BY l.Nombre, p.FechaHoraInicio;

/* ---------------------------------------------------------------------------------------------------------------------
   4. Detenciones de cámara cuyo id no tiene parada en CAM_Paradas, con la parada más cercana de la misma cámara
      (±30 min). Si sigue en curso es normal; si la cámara ya cerró OTRA parada que la cubre, es H2.
   --------------------------------------------------------------------------------------------------------------------- */
SELECT d.Codigo,
       l.Nombre                                            AS Linea,
       c.Codigo                                            AS Camara,
       d.EstadoActual,
       d.IdentificadorParadaCamara,
       SWITCHOFFSET(d.FechaHoraParada, '-03:00')           AS ParadaDetencion,
       SWITCHOFFSET(d.FechaHoraArranqueDetectada, '-03:00') AS ArranqueDetectado,
       cerca.IdentificadorExterno                          AS ParadaCercana,
       SWITCHOFFSET(cerca.FechaHoraInicio, '-03:00')       AS InicioParadaCercana,
       SWITCHOFFSET(cerca.FechaHoraFin, '-03:00')          AS FinParadaCercana,
       cerca.FinIncierto                                   AS FinInciertoCercana,
       DATEDIFF(second, d.FechaHoraParada, cerca.FechaHoraInicio) AS DiferenciaInicioSegundos,
       CASE WHEN cerca.ParadaCamaraId IS NOT NULL
                 AND cerca.FechaHoraInicio <= DATEADD(minute, 1, d.FechaHoraParada) AND cerca.FechaHoraFin > d.FechaHoraParada
            THEN 1 ELSE 0 END                              AS LaCubreOtraParada
FROM mnt.DET_Detenciones d
JOIN mnt.ABM_Lineas l ON l.LineaId = d.LineaId
LEFT JOIN mnt.CAM_Camaras c ON c.CamaraId = d.CamaraId
OUTER APPLY (
    SELECT TOP (1) p2.ParadaCamaraId, p2.IdentificadorExterno, p2.FechaHoraInicio, p2.FechaHoraFin, p2.FinIncierto
    FROM mnt.CAM_Paradas p2
    WHERE p2.CamaraId = d.CamaraId
      AND p2.FechaHoraInicio BETWEEN DATEADD(minute, -30, d.FechaHoraParada) AND DATEADD(minute, 30, d.FechaHoraParada)
    ORDER BY ABS(DATEDIFF(second, p2.FechaHoraInicio, d.FechaHoraParada))
) cerca
WHERE d.OrigenRegistro = 'CAMARA' AND d.Eliminada = 0
  AND d.IdentificadorParadaCamara IS NOT NULL
  AND d.DetencionAnteriorId IS NULL
  AND d.FechaHoraParada >= @Desde
  AND NOT EXISTS (SELECT 1 FROM mnt.CAM_Paradas p WHERE p.IdentificadorExterno = d.IdentificadorParadaCamara)
ORDER BY l.Nombre, d.FechaHoraParada;

/* ---------------------------------------------------------------------------------------------------------------------
   5. Dos detenciones de cámara (no continuaciones) superpuestas en la misma cámara: dos detenciones para la misma parada
   --------------------------------------------------------------------------------------------------------------------- */
SELECT c.Codigo                                            AS Camara,
       d1.Codigo                                           AS Detencion1,
       SWITCHOFFSET(d1.FechaHoraParada, '-03:00')          AS Parada1,
       SWITCHOFFSET(d1.FechaHoraArranqueDetectada, '-03:00') AS Arranque1,
       d2.Codigo                                           AS Detencion2,
       SWITCHOFFSET(d2.FechaHoraParada, '-03:00')          AS Parada2,
       SWITCHOFFSET(d2.FechaHoraArranqueDetectada, '-03:00') AS Arranque2
FROM mnt.DET_Detenciones d1
LEFT JOIN mnt.CAM_Paradas p1 ON p1.IdentificadorExterno = d1.IdentificadorParadaCamara
JOIN mnt.DET_Detenciones d2
  ON d2.CamaraId = d1.CamaraId AND d2.DetencionId > d1.DetencionId
 AND d2.OrigenRegistro = 'CAMARA' AND d2.Eliminada = 0 AND d2.DetencionAnteriorId IS NULL
 AND d2.FechaHoraParada >= d1.FechaHoraParada
 AND d2.FechaHoraParada < COALESCE(d1.FechaHoraArranqueDetectada, p1.FechaHoraFin, DATEADD(hour, 8, d1.FechaHoraParada))
LEFT JOIN mnt.CAM_Camaras c ON c.CamaraId = d1.CamaraId
WHERE d1.OrigenRegistro = 'CAMARA' AND d1.Eliminada = 0 AND d1.DetencionAnteriorId IS NULL
  AND d1.FechaHoraParada >= @Desde
ORDER BY c.Codigo, d1.FechaHoraParada;

/* ---------------------------------------------------------------------------------------------------------------------
   6. (segunda causa, 28/12) Detenciones de cámara SIN DECLARAR cuya parada terminó con FIN CIERTO y que se ven más largas
      que la parada (incluye las que SÍ tienen arranque detectado: cortadas por el cambio de turno). Una fila por parte.
      Diagnostico:
        LLEGO_TARDE_DESPUES_DEL_CORTE  la cerrada llegó (LlegoLaCerrada) después de que el cambio de turno cortó la detención:
                                       el arranque quedó en el corte (p. ej. 13:00) y la parte del turno siguiente no
                                       corresponde. Reproducido en CierreDetencionFinCiertoTests (test 4).
        CERRADA_BAJO_UMBRAL            la cerrada no llegó al umbral (SuperaUmbral = 0) pero la detención existía (nació de la
                                       en curso): no se cerraba. Mirar UmbralAlLlegar vs UmbralHoy (¿lo cambiaron?). Test 2.
        PARADA_GUARDADA_SIN_CIERRE     la parada está en CAM_Paradas y llegó antes del fin del turno, pero la detención no
                                       recibió el arranque: el lote se cortó después de guardar las paradas (error en el paso
                                       de detenciones y el lote no se volvió a procesar bien). Buscar en el log de la API, a la
                                       hora de LlegoLaCerrada, "Lote de conteo por cámara rechazado", "Error de negocio" (409
                                       "Otro usuario modificó...") o "Error no manejado", y en el servicio la carpeta
                                       pendientes\<cámara>\rechazados. Test 3.
        OTRA                           ninguna de las anteriores.
      MinutosMostrados = lo que muestran las pantallas (parada → arranque detectado, o fin del turno si no hay).
   --------------------------------------------------------------------------------------------------------------------- */
SELECT d.Codigo,
       l.Nombre                                            AS Linea,
       c.Codigo                                            AS Camara,
       CASE WHEN d.DetencionAnteriorId IS NULL THEN 0 ELSE 1 END AS EsContinuacion,
       (SELECT COUNT(*) FROM mnt.DET_Detenciones s WHERE s.DetencionAnteriorId = d.DetencionId) AS TieneContinuacion,
       SWITCHOFFSET(d.FechaHoraParada, '-03:00')           AS ParadaDetencion,
       SWITCHOFFSET(d.FechaHoraArranqueDetectada, '-03:00') AS ArranqueDetectado,
       SWITCHOFFSET(p.FechaHoraInicio, '-03:00')           AS InicioParada,
       SWITCHOFFSET(p.FechaHoraFin, '-03:00')              AS FinParada,
       CAST(p.DuracionSegundos / 60.0 AS decimal(8, 1))    AS MinutosParada,
       DATEDIFF(second, d.FechaHoraParada, COALESCE(d.FechaHoraArranqueDetectada, tp.FinReal, tp.FinProgramado)) / 60 AS MinutosMostrados,
       p.SuperaUmbral,
       p.UmbralSegundos                                    AS UmbralAlLlegar,
       c.UmbralDetencionSegundos                           AS UmbralHoy,
       SWITCHOFFSET(d.FechaHoraCreacion, '-03:00')         AS NacioLaDetencion,
       SWITCHOFFSET(p.FechaHoraCreacion, '-03:00')         AS LlegoLaCerrada,
       DATEDIFF(minute, p.FechaHoraFin, p.FechaHoraCreacion) AS MinutosDeAtrasoDeLaCerrada,
       SWITCHOFFSET(tp.FinProgramado, '-03:00')            AS FinTurno,
       SWITCHOFFSET(tp.FinReal, '-03:00')                  AS FinRealTurno,
       tp.Estado                                           AS EstadoTurno,
       CASE WHEN d.FechaHoraArranqueDetectada IS NOT NULL AND d.FechaHoraArranqueDetectada > p.FechaHoraFin
                 AND p.FechaHoraCreacion >= d.FechaHoraArranqueDetectada                            THEN 'LLEGO_TARDE_DESPUES_DEL_CORTE'
            WHEN d.FechaHoraParada >= p.FechaHoraFin                                                THEN 'LLEGO_TARDE_DESPUES_DEL_CORTE'
            WHEN d.FechaHoraArranqueDetectada IS NULL AND p.SuperaUmbral = 0                        THEN 'CERRADA_BAJO_UMBRAL'
            WHEN d.FechaHoraArranqueDetectada IS NULL AND p.FechaHoraCreacion < tp.FinProgramado    THEN 'PARADA_GUARDADA_SIN_CIERRE'
            ELSE 'OTRA' END                                AS Diagnostico
FROM mnt.DET_Detenciones d
JOIN mnt.ABM_Lineas l ON l.LineaId = d.LineaId
LEFT JOIN mnt.CAM_Camaras c ON c.CamaraId = d.CamaraId
JOIN mnt.CAM_Paradas p ON p.IdentificadorExterno = LEFT(d.IdentificadorParadaCamara, CHARINDEX('#', d.IdentificadorParadaCamara + '#') - 1)
LEFT JOIN mnt.PRD_TurnosProduccion tp ON tp.TurnoProduccionId = d.TurnoProduccionId
WHERE d.OrigenRegistro = 'CAMARA' AND d.Eliminada = 0
  AND d.FechaHoraParada >= @Desde
  AND d.EstadoActual = 'PENDIENTE_JUSTIFICACION'
  AND p.FechaHoraFin IS NOT NULL AND p.FinIncierto = 0
  AND (d.FechaHoraArranqueDetectada IS NULL OR d.FechaHoraArranqueDetectada > p.FechaHoraFin OR d.FechaHoraParada >= p.FechaHoraFin)
ORDER BY l.Nombre, p.FechaHoraInicio, d.FechaHoraParada;
