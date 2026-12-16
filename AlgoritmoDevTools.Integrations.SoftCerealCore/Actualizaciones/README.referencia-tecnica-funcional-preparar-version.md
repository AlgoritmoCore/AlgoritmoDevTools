# Preparar versión desde DevTools

La herramienta trabaja con la rama local de **AlgoritmoCore** y la del frontend. Usa el preparador del checkout de Core, en `Dev/Prepare-Release.ps1`. Necesitás PowerShell 7 (`pwsh`), Git con Git Bash y Python 3.9 o posterior. En **Configuraciones → Repositorios** elegí la carpeta que contiene Core. Si el frontend está en otra ubicación, usá **Elegir carpeta del frontend** cada vez que abras la herramienta.

## Flujo de trabajo

1. Actualizá las ramas y etiquetas de ambos repositorios y confirmá el código que querés entregar. Para un parche, usá la rama `release/AAAA.M` en Core y en el frontend, incluso si reutilizás la imagen anterior. El preparador admite un borrador local del salto en la carpeta de destino.
2. Abrí **Preparar versión**. Revisá las ramas y los commits. Elegí parche, Current o LTS. En un parche podés elegir todos los componentes, backend, frontend, Compose o una lista de servicios con frontend opcional.
3. Si se inicia la cadena SQL, comprobá la versión publicada de partida y confirmala expresamente. Por ejemplo, para el salto de 2026.31.1 a 2026.31.2 la base es 2026.31.1. Se registra el commit exacto del tag de origen para verificar el primer salto.
4. Usá **Calcular vista previa**. Si hay cambios pendientes u otros impedimentos, resolvelos y volvé a calcular. **Confirmar y preparar** crea los commits locales de preparación. El preparador verifica de nuevo la solicitud y los repositorios. Ante un error, revisá el estado de ambos repositorios antes de reintentar.
5. Para una entrega con backend, abrí **Planes de actualización** y consolidá la instalación y el upgrade de la versión indicada. Si quedó un plan anterior y cambió el código, usá **Cambiar origen o destino → Regenerar con el checkout actual**. Revisá las decisiones y los pasos particulares. Repetí la validación integral y confirmá los archivos SQL y sus evidencias en Git. Para ensayar en tu equipo, elegí **Validación integral con copia local**, seleccioná el perfil y el catálogo local de la referencia original o usá **Traer referencia a localhost**. El ensayo sigue requiriendo el instalador acreditado. Podés reutilizar una copia anterior si SQL Server conserva el historial de su restauración en msdb. Si falta el historial, traé nuevamente la referencia con otro nombre. Si después de la preparación solo se confirmaron artefactos SQL de esta versión y sigue vigente la validación de la instalación o del salto para ese destino, DevTools conserva el commit del plan y oculta la opción de cambiarlo al checkout actual. Un parche que reutiliza el backend conserva la entrega SQL anterior.
6. Volvé a **Preparar versión** y elegí **Verificar**. Enviá los commits a Git después de la verificación. Building vuelve a comprobar la entrega, construye y publica. DevTools no hace push ni crea tags.

## Estado y pruebas

La selección de componentes y el token de la vista previa quedan en memoria. El resultado JSON pasa por un archivo temporal que se elimina al finalizar cada operación. Las versiones preparadas se vuelven a leer del manifiesto de Core. Evitá editar los repositorios durante la preparación. Cambiar de pantalla deja terminar la operación en curso.

Las pruebas en `PrepararVersionTest.cs` usan un script temporal, sin commits. Cubren los argumentos del parche y de LTS, la protección de la vista previa, el control de errores y la verificación de la entrega. La lógica de cálculo, los commits y la validación de artefactos pertenecen al repositorio de Core.
