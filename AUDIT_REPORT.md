# AUDIT_REPORT.md — Auditoría Técnica, de Seguridad y Estabilidad (`v0.6.1`)

**Fecha:** 2026-12-17  
**Alcance:** Revisión completa de código fuente desde `v0.1.0` hasta `v0.6.0` (previa a la Fase 6).  
**Resultado:** **0 errores, 0 advertencias**, **96/96 pruebas xUnit en verde** (+10 pruebas de regresión específicas de auditoría) y smoke test de `Recast.exe` v0.6.1 aprobado.

---

## 1. Hallazgos reales detectados y correcciones aplicadas

### A. Seguridad PDF (Crítico)
1. **Degradación silenciosa de maquetación en `PdfRedactionService.cs` (Crítico):**
   - *Hallazgo:* Si `Poppler` no estaba instalado, `RenderAndBurnNativeSkia` redibujaba únicamente el texto extraído sobre un fondo blanco, destruyendo silenciosamente imágenes, tablas, logotipos y vectores del PDF original sin avisar al usuario.
   - *Corrección:* Ahora `RedactAsync` exige `Poppler` por defecto (`AllowTextOnlyFallback = false`) y devuelve un aviso claro para instalarlo en 1 clic desde *Motores*. El modo degradado solo-texto pasa a ser opt-in explícito con advertencia visible en la UI.
2. **Fuga de texto censurado en metadatos, marcadores y anotaciones en `PdfRedactionService.cs` (Crítico):**
   - *Hallazgo:* Aunque el flujo de texto de las páginas censuradas se destruía, los metadatos `/Info` (`Title`, `Author`, `Subject`, `Keywords`, `Creator`), `/Metadata` (XMP), `/Outlines` (marcadores) y `/Annots` podían conservar el texto secreto.
   - *Corrección:* Saneamiento automático de `/Info`, eliminación de `/Metadata`, `/Outlines` y `/Names`, limpieza de anotaciones coincidentes en páginas no afectadas, y ampliación de `VerifyZeroLeakWithPdfPig` para auditar **todas las páginas**, `Information`, anotaciones y bytes en bruto del PDF resultante.
3. **Contraseñas en texto plano en `ProcessStartInfo.ArgumentList` en `PdfProtectionService.cs` (Crítico):**
   - *Hallazgo:* `ProtectAsync` pasaba las contraseñas de usuario y propietario como argumentos directos de `qpdf.exe`, visibles durante la ejecución mediante monitores de procesos de Windows (`Win32_Process.CommandLine`).
   - *Corrección:* Paso exclusivo mediante `@argsfile` temporal UTF-8 sin BOM (sin línea en blanco final) creado con **ACL restringida al usuario actual** (`FileSecurity`) y borrado seguro con sobrescritura a ceros (`SecureDeleteTempFile`) en `finally`. Misma protección aplicada a `--password-file` en `UnlockAsync`, con soporte validado para `userPw` vacío, espacios, comillas, guiones iniciales `-` y `&`.
4. **Crash en `ApplyVisualSignatureAsync` y endurecimiento de `PdfSignatureService.cs` (Alto):**
   - *Hallazgo 1 (Crash real):* `ApplyVisualSignatureAsync` leía `doc.PageCount` después de `doc.Save(outputPdf)`, lo que lanza `InvalidOperationException` en `PDFsharp 6.2.4`.
   - *Hallazgo 2:* La búsqueda de `/Contents <0000...>` empezaba en el byte 0 del archivo y `IncludeOption` era `EndCertOnly` (omitiendo CAs intermedias en certificados corporativos).
   - *Corrección:* Captura de `targetPage` antes de `doc.Save`, búsqueda de `/Contents` a partir de `byteRangePos`, `X509IncludeOption.ExcludeRoot`, lectura del último `/ByteRange` (soporte multifirma) y validador estructural independiente `ValidateSignedPdfStructure` que comprueba cabecera `%PDF-`, cada desplazamiento de objeto de la tabla `xref` (`<obj> <gen> obj`), cobertura 100 % exacta de `/ByteRange` excluyendo `<...>` y firma criptográfica `SignedCms`.

### B. `PDFsharp`, Unicode, Rendimiento y Fugas de Memoria/Temporales
5. **Crash en `PdfCheckBoxField.Checked` sin diccionario `/AP` y tofu `□` en `PdfEditService.cs` (Alto):**
   - *Hallazgo 1 (Crash real descubierto por el test de auditoría):* En `PDFsharp 6.2.4`, asignar `cb.Checked = true` sobre un checkbox sin `/AP` lanza `ArgumentNullException("value")`.
   - *Hallazgo 2:* Al aplanar checkboxes con `"✓"` en Arial estándar de Windows, el glifo `U+2713` puede renderizarse como cuadrado vacío (`□`).
   - *Corrección:* Asignación directa de `/V` y `/AS` detectando el estado encendido de `/AP/N` (con respaldo `/Yes`) y dibujo vectorial del check con `gfx.DrawLines(...)`. Verificado end-to-end con caracteres españoles/símbolos (`áéíóúÁÉÍÓÚñÑ€¿¡`) en Text, CheckBox y ComboBox.
6. **Complejidad LCS en `PdfCompareService.cs` (Medio):**
   - *Hallazgo:* `ComputeLcsDiff` asignaba la matriz DP completa sin recortar prefijos ni sufijos comunes y con un tope alto de 2M celdas (8 MB/página).
   - *Corrección:* Recorte $O(N)$ de prefijo y sufijo idénticos (0 bytes de matriz DP en páginas sin cambios), tope estricto de 250 000 celdas ($\le 1$ MB) y soporte de `CancellationToken`. Probado con PDFs de **120 páginas** en **< 100 ms**.
7. **Fugas de archivos temporales detectadas (Medio):**
   - *Hallazgo 1:* En `ArchiveConverter.cs`, `intermediateTar` se creaba en `%TEMP%` fuera de `tempDir` y nunca se borraba en `finally`.
   - *Hallazgo 2:* En `PdfSuiteView.axaml.cs`, cada firma dibujada a mano alzada creaba `recast-sig-*.png` en `%TEMP%` sin limpiarlo al volver o cerrar.
   - *Corrección:* Borrado garantizado de `intermediateTar` en `finally` y registro/limpieza de firmas temporales + `CancellationTokenSource` cancelado en `PdfSuiteViewModel.BackToCatalog()` y `Dispose()`.

### C. Procesos Huérfanos, Rutas Hostiles y Watch Folder
8. **Detección prematura en `WatchFolderService.cs` durante copias grandes (Crítico):**
   - *Hallazgo:* `WaitUntilFileReadableAsync` abría el archivo con `FileShare.ReadWrite` (que tiene éxito mientras otro proceso sigue escribiendo) y no comprobaba si el tamaño había dejado de crecer.
   - *Corrección:* Sustituido por `WaitUntilFileStableAsync` con `FileShare.Read` (rechaza escritores activos) + verificación de tamaño idéntico en comprobaciones consecutivas, deduplicación por ruta y cancelación limpia al detener/cerrar.
9. **Procesos hijos huérfanos al cerrar la app en `ProcessRunner.cs` (Medio):**
   - *Hallazgo:* Aunque cancelar un token ya invocaba `Kill(entireProcessTree: true)`, cerrar la ventana con una herramienta PDF en curso no mataba procesos hijos no enlazados a la cola.
   - *Corrección:* Registro global de procesos activos `ActiveProcesses` y `ProcessRunner.KillAllActiveProcesses()` invocado en `MainWindowViewModel.Dispose()`.
10. **Rutas hostiles y prefijo `\\?\` en `WindowsPathHelper.cs` (Medio):**
    - *Corrección:* Añadido `ToCliSafePath` para no pasar `\\?\` innecesario a CLIs externas cuando la ruta tiene `< 260` caracteres; validado end-to-end con `[test] (copia) áñ.pdf`.

### D. Mantenibilidad, DPI y Privacidad
11. **Versiones duplicadas y desincronizadas (Bajo/Medio):**
    - *Hallazgo:* Existían 6 archivos con versiones manuales y 3 `User-Agent` obsoletos (`0.2.0`, `0.3.1`, `0.5.0`) en `PdfOptimizeService`, `PortableEngineDownloader` y `GitSelfUpdateService`.
    - *Corrección:* Fuente única de verdad en `Directory.Build.props` (`0.6.1`) + `AppVersionInfo` consumido dinámicamente por Core, App y los scripts `build-portable.ps1` / `build-setup.ps1`.
12. **Recorte visual en DPI 125 % / 150 % en `PdfSuiteView.axaml` (Medio):**
    - *Hallazgo:* 8 paneles de herramientas PDF (Dividir, Comprimir, Reparar, OCR, Office/HTML a PDF, PDF a Imágenes/Office/Archivo) no tenían `ScrollViewer` exterior.
    - *Corrección:* Todos los paneles de formulario envueltos en `ScrollViewer`, manteniendo **0 colores HEX hardcodeados** y contraste WCAG AA en los 9 temas.
13. **Cero tráfico de red al arrancar:**
    - Verificado que con configuración por defecto (`CheckOnStartup = false`) no se ejecuta ninguna petición HTTP hasta acción explícita del usuario.

---

## 2. Pruebas manuales pendientes para Windows limpio / Inno Setup
Dado que el PC de desarrollo tiene `.NET 10 SDK` instalado y no cuenta con todos los binarios externos preinstalados ni con Inno Setup en el PATH, las siguientes pruebas quedan pendientes de validación manual en una máquina/VM Windows 10/11 limpia antes de publicar `v1.0.0`:
1. Ejecutar `Recast-Setup-*.exe` (compilado con Inno Setup en `scripts/build-setup.ps1`) en un Windows 10/11 recién formateado sin `.NET 10 Runtime` y confirmar arranque sin permisos de administrador.
2. Ejecutar un PDF firmado con certificado real en **Adobe Acrobat Reader** y **Microsoft Edge** para confirmar el panel verde/válido de firma y cadena de confianza.
3. Probar `Proteger AES-256` y `Desbloquear` con un binario real de **QPDF 11+** instalado desde *Motores* usando contraseñas con espacios, comillas y `userPw` vacío.
4. Probar `Censurar` con un binario real de **Poppler** instalado sobre un PDF con imágenes y gráficos vectoriales verificando preservación visual a 300 DPI.
5. Verificar visualmente todos los paneles de `Recast.exe` en pantallas con escalado Windows al **125 % y 150 %** en los 9 temas.
