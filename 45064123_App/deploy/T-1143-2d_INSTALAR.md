# T-1143 · 2d (rehecho) · Instalar: UN solo tablero para el operador

Para Emiliano. Servidor de la app **2k22recimgProd (172.16.18.52)**. Rama `agente-psag-conv/T-1143-2d`, que sale de
**0e17af5 = lo que está hoy en producción**: se puede instalar sola.

- **Sin SQL.** No se corre ningún script ni se toca la base: sólo se reinstalan **API y Web**.
- Hay **un paso de configuración** (Configuración → Roles y permisos): destildar VER del gerencial para OPERARIO.
- Probado: `dotnet test` completo en SQLite y la integración en SQL Server de TEST (`PSAG_Mantenimiento_TEST`).

## 0. Qué cambia

| Dónde | Antes (2d original) | Ahora |
|---|---|---|
| Operario (obligado a turno) | Dos tableros: "Tablero del turno" y el gerencial (si se le daba el permiso). Al ir al gerencial por el menú quedaba en el modo operario, sin fecha/línea/turno | **Un solo tablero** (`/produccion/tablero`): su turno, como siempre (declara, refresco en vivo, tolerancia, relevo) + botón **"Ver otro turno"** (fecha, SUS líneas, turno) |
| Mirando otro turno | — | Cartel amarillo arriba: **"Estás viendo T1 del 21/12/2026 · TANGO 2 · sólo lectura"** y botón **"Volver a mi turno"**. Sin Declarar ni aviso de pendientes; los modales en sólo lectura. Un turno cerrado no se refresca; un turno abierto de otra línea suya, sí |
| Permiso | Ver otros turnos pedía VER del **gerencial** | Alcanza VER de **"Tablero del turno"** (`PRODUCCION.TABLERO`, que OPERARIO ya tiene) limitado a sus líneas asignadas |
| Gerencial | El operario lo podía ver en el menú | Sólo supervisión y gerencia. El obligado a turno **no lo ve en el menú aunque tenga el permiso**, y si entra por la dirección va a su tablero |
| Supervisor | Del tablero al gerencial por el menú quedaba en el modo anterior (mismo error) | Arreglado: cada tablero es su propia página; el menú cambia de modo bien |

Reglas de alcance (API):

- Obligado a turno: otros turnos **sólo de sus líneas asignadas** (sin líneas, ninguna); otra línea → 403 "Línea no asignada".
  Con su turno abierto **y también en la tolerancia** (sólo lectura). Sin turno → 409 como siempre (sólo ve Inicio de turno).
- Supervisor / gerencia / administrador con el gerencial: como hasta hoy (regla de T-802).
- Quien no es obligado y tiene **sólo** "Tablero del turno" (sin el gerencial): sus líneas asignadas (sin líneas, ninguna).

## 1. Publicar API + Web

En la máquina donde se arma el paquete (como siempre), desde la rama `agente-psag-conv/T-1143-2d`:

```powershell
cd <repo>\45064123_App
.\deploy\02-Publicar-Aplicacion.ps1 -OutputPath "C:\PSAG\Mantenimiento"
```

El 02 guarda la versión anterior en `C:\PSAG\Mantenimiento\backups\<fecha>` (sirve para la vuelta atrás).
Como siempre, el 02 regenera `Api\appsettings.Production.json`: volver a poner lo propio del servidor (cadena de conexión,
`Calidad:ClaveIngesta`, etc.).

En el servidor:

```powershell
Stop-Service PSAG_Mantenimiento_API
# copiar Api\ y Web\ nuevas sobre C:\PSAG\Mantenimiento (como en cada actualización)
Start-Service PSAG_Mantenimiento_API
```

`/health` → `Healthy`. En el navegador, **Ctrl+F5** (la Web es Blazor: si queda la versión vieja en caché, recargar forzado).

## 2. Configuración: sacarle el gerencial a OPERARIO

Como administrador: **Configuración → Roles y permisos → OPERARIO** → opción **"Tablero de producción (gerencial)"** →
**destildar VER** → Guardar.

- Es lo que se le había dado en el 2d original. Ya no hace falta: "Ver otro turno" usa el permiso del propio tablero.
- Aunque quede tildado, el obligado a turno no ve el ítem en el menú y la dirección lo lleva a su tablero (defensa en
  código), pero conviene dejar la matriz limpia: el gerencial es de SUPERVISOR, GERENCIA y ADMINISTRADOR.
- Verificar que OPERARIO siga con VER en **"Tablero del turno"** (no tocar).

## 3. Verificación en planta (con un operario, 5 minutos)

1. El operario entra y toma su turno → cae en **Tablero del turno** (su línea, su turno, puede declarar).
2. En el menú (Dashboard) ve **"Tablero del turno"** y **no** ve "Tablero de producción (gerencial)".
3. Toca **"Ver otro turno"** → aparecen Fecha, Línea y los botones de turno. En Línea **sólo sus líneas asignadas**.
   Su turno aparece marcado "(mío)".
4. Elige la fecha de ayer y un turno → arriba el cartel **"Estás viendo T… del dd/mm/aaaa · LÍNEA · sólo lectura"**.
   No aparece el aviso rojo de pendientes; en "Pendientes de declarar" no hay botón Declarar.
5. Toca **"Volver a mi turno"** → vuelve a su turno, con Declarar.
6. (Opcional) Escribe en la barra de direcciones `.../produccion/tablero/gerencial` → lo lleva a su tablero.
7. Con un **supervisor**: menú "Tablero del turno" → menú "Tablero de producción (gerencial)" → tienen que aparecer
   fecha, línea y turno **sin recargar** la página (era el error). Y las alertas de supervisor, como siempre.

Si en el paso 3 la lista de líneas sale vacía: el operario no tiene líneas asignadas (Configuración → Usuarios → líneas
habilitadas). Si da "Sin permiso": falta VER de "Tablero del turno" para OPERARIO.

## 4. Vuelta atrás

No hay nada en la base, así que es sólo volver a los binarios anteriores:

```powershell
Stop-Service PSAG_Mantenimiento_API
# copiar C:\PSAG\Mantenimiento\backups\<fecha>\Api y \Web sobre C:\PSAG\Mantenimiento\Api y \Web
Start-Service PSAG_Mantenimiento_API
```

Con la versión anterior, el operario sólo ve otros turnos con VER del gerencial: si se quiere ese comportamiento, volver a
tildar VER de "Tablero de producción (gerencial)" para OPERARIO (paso 2 al revés).
