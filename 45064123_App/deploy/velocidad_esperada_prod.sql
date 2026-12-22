-- ==============================================================================
-- velocidad_esperada_prod.sql · T-1216 · Velocidad de marcha esperada por línea + producto + vigencia.
-- SOLO LECTURA: sólo SELECT (no cambia nada). Se puede correr las veces que haga falta.
--   sqlcmd -S <servidor> -d PSAG_Mantenimiento -I -f 65001 -W -s "|" -i velocidad_esperada_prod.sql -o velocidad_esperada.txt
--
-- velocidad esperada (m/min) = mangas objetivo por turno × metros por manga del producto ÷ minutos del turno de referencia
--   (PRD_ParametrosLineaProducto.MangasObjetivoTurno y MinutosTurnoReferencia; ABM_ProductosMaestro.MetrosPorManga).
--   Redondeo a 1 decimal, punto medio hacia arriba (igual que VelocidadEsperadaReglas en la app). Control: TANGO 2 +
--   SH 30 = 11.200 × 30 ÷ 480 = 700 m/min. Es lo que reemplaza los 670 m/min fijos de la raya del gráfico de velocidad.
-- Falta: "objetivo" (MangasObjetivoTurno vacío o 0), "metros" (MetrosPorManga vacío o 0), "minutos" (≤ 0), o "ninguno".
-- Vigencia (hoy en hora de planta, Argentina): VIGENTE = la de "desde" más nueva que ya empezó; FUTURA; REEMPLAZADA.
-- Nota: la app usa el SNAPSHOT del tramo de producto del turno; esta consulta muestra el parámetro de hoy con los metros
--   por manga de hoy del producto (lo que tomará el próximo tramo que se declare).
-- ==============================================================================

SET NOCOUNT ON;

DECLARE @Hoy date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'Argentina Standard Time' AS date);

WITH Parametros AS (
    SELECT
        l.[Orden] AS [LineaOrden], l.[Nombre] AS [Linea], pm.[Orden] AS [ProductoOrden], pm.[Codigo] AS [ProductoCodigo],
        pm.[Nombre] AS [Producto], pm.[Activo] AS [ProductoActivo], p.[ParametroLineaProductoId], p.[VigenteDesde],
        p.[Habilitado], p.[MangasObjetivoTurno], p.[MinutosTurnoReferencia], pm.[MetrosPorManga],
        ROW_NUMBER() OVER (PARTITION BY p.[LineaId], p.[ProductoMaestroId]
                           ORDER BY CASE WHEN p.[VigenteDesde] <= @Hoy THEN 0 ELSE 1 END, p.[VigenteDesde] DESC) AS [Orden]
    FROM [mnt].[PRD_ParametrosLineaProducto] p
    INNER JOIN [mnt].[ABM_Lineas] l ON l.[LineaId] = p.[LineaId]
    INNER JOIN [mnt].[ABM_ProductosMaestro] pm ON pm.[ProductoMaestroId] = p.[ProductoMaestroId]
),
Calculo AS (
    SELECT *,
        CASE WHEN [VigenteDesde] > @Hoy THEN N'FUTURA'
             WHEN [Orden] = 1 THEN N'VIGENTE'
             ELSE N'REEMPLAZADA' END AS [Vigencia],
        CASE WHEN ISNULL([MangasObjetivoTurno], 0) > 0 AND ISNULL([MetrosPorManga], 0) > 0 AND [MinutosTurnoReferencia] > 0
             THEN ROUND(CAST([MangasObjetivoTurno] AS decimal(18, 6)) * CAST([MetrosPorManga] AS decimal(18, 6))
                        / CAST([MinutosTurnoReferencia] AS decimal(18, 6)), 1)
        END AS [VelocidadEsperadaCruda],
        NULLIF(CONCAT(
            CASE WHEN ISNULL([MangasObjetivoTurno], 0) <= 0 THEN N'objetivo / ' END,
            CASE WHEN ISNULL([MetrosPorManga], 0) <= 0 THEN N'metros / ' END,
            CASE WHEN ISNULL([MinutosTurnoReferencia], 0) <= 0 THEN N'minutos / ' END), N'') AS [FaltaCruda]
    FROM Parametros
)
SELECT
    [Linea], [ProductoCodigo], [Producto],
    CASE WHEN [ProductoActivo] = 1 THEN N'sí' ELSE N'no' END AS [ProductoActivo],
    CONVERT(char(10), [VigenteDesde], 103) AS [VigenteDesde], [Vigencia],
    CASE WHEN [Habilitado] = 1 THEN N'sí' ELSE N'no' END AS [Habilitado],
    [MangasObjetivoTurno], [MinutosTurnoReferencia], CAST([MetrosPorManga] AS decimal(9, 2)) AS [MetrosPorManga],
    CAST([VelocidadEsperadaCruda] AS decimal(9, 1)) AS [VelocidadEsperadaMMin],
    ISNULL(LEFT([FaltaCruda], LEN([FaltaCruda]) - 2), N'ninguno') AS [Falta]
FROM Calculo
ORDER BY [LineaOrden], [Linea], [ProductoOrden], [Producto], [VigenteDesde] DESC;

-- Resumen: parámetros VIGENTES y habilitados sin velocidad esperada (el tablero los muestra "sin referencia").
WITH Vigentes AS (
    SELECT l.[Orden] AS [LineaOrden], l.[Nombre] AS [Linea], pm.[Nombre] AS [Producto], p.[MangasObjetivoTurno],
           pm.[MetrosPorManga], p.[MinutosTurnoReferencia], p.[Habilitado],
           ROW_NUMBER() OVER (PARTITION BY p.[LineaId], p.[ProductoMaestroId] ORDER BY p.[VigenteDesde] DESC) AS [Orden]
    FROM [mnt].[PRD_ParametrosLineaProducto] p
    INNER JOIN [mnt].[ABM_Lineas] l ON l.[LineaId] = p.[LineaId]
    INNER JOIN [mnt].[ABM_ProductosMaestro] pm ON pm.[ProductoMaestroId] = p.[ProductoMaestroId]
    WHERE p.[VigenteDesde] <= @Hoy
)
SELECT [Linea], [Producto],
    CASE WHEN ISNULL([MangasObjetivoTurno], 0) <= 0 THEN N'falta' ELSE N'ok' END AS [Objetivo],
    CASE WHEN ISNULL([MetrosPorManga], 0) <= 0 THEN N'falta' ELSE N'ok' END AS [Metros],
    CASE WHEN ISNULL([MinutosTurnoReferencia], 0) <= 0 THEN N'falta' ELSE N'ok' END AS [Minutos]
FROM Vigentes
WHERE [Orden] = 1 AND [Habilitado] = 1
  AND (ISNULL([MangasObjetivoTurno], 0) <= 0 OR ISNULL([MetrosPorManga], 0) <= 0 OR ISNULL([MinutosTurnoReferencia], 0) <= 0)
ORDER BY [LineaOrden], [Linea], [Producto];

-- Líneas activas sin ningún parámetro línea + producto vigente (en el tablero: sin referencia en cualquier producto).
SELECT l.[Nombre] AS [LineaSinParametroVigente]
FROM [mnt].[ABM_Lineas] l
WHERE l.[Activo] = 1
  AND NOT EXISTS (SELECT 1 FROM [mnt].[PRD_ParametrosLineaProducto] p WHERE p.[LineaId] = l.[LineaId] AND p.[VigenteDesde] <= @Hoy)
ORDER BY l.[Orden], l.[Nombre];
