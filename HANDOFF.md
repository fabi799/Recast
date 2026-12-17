# HANDOFF.md — Registro Vivo de Estado y Checkpoints

**Última actualización:** 2026-12-17  
**Fase actual:** **Parche `v1.0.1` publicado en `main` y GitHub Releases** (listo para probar el autoactualizador desde `v1.0.0`)  
**Rama activa:** `dev`  
**Remoto GitHub:** `https://github.com/fabi799/Recast` (público)  
**Estado:** 104/104 pruebas xUnit aprobadas, 0 advertencias/errores, **11/11 motores listos**, **63/63 conversiones reales OK**, `Recast-Setup-1.0.1.exe` + `Recast-Portable-1.0.1-win-x64.zip` + `SHA256SUMS.txt` publicados.

---

## 1. Qué está terminado
- **Fase 0 (`v0.1.0`):** Gobernanza Git (`main`/`dev`), `.gitignore` estricto, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`.
- **Fase 1 (`v0.2.0` + `v0.2.1`):** Rebrand a **Recast**, icono propio (`recast.ico`/`recast-logo.png`), sistema visual **Estudio Grafito** simplificado con iconos vectoriales, barra I/O slim con Flyout, Watch Folder, Drag & Drop, anticolisión no destructiva, gestor de 11 motores locales y Autoactualizador Git apuntando a `fabi799/Recast`.
- **Fase 2 (`v0.3.0`):** Detección real por firma/MIME (`FormatDetector`), **Verificador estricto de compatibilidad** (`FormatCompatibilityRegistry` en UI + router), cola concurrente (`ConversionQueueManager`), convertidor 100 % nativo `JSON/YAML/TOML/XML/CSV/TSV`, wrappers `7z`, `ImageMagick` y `FFmpeg` (`-c copy`, audio, subtítulos).
- **Arquitectura de Portabilidad Total y «Instalar y usar» (`v0.3.1`):**
  - `Core/Settings/AppRuntimeEnvironment.cs`: detección automática **Modo Instalado** (`%AppData%\Recast` + `%LocalAppData%\Recast\bin`, cero escrituras en la carpeta del `.exe`) vs. **Modo Portable** (`portable.mode` junto a `Recast.exe`, todo en `data/` y `bin/` relativos sin rastro en `%AppData%` ni Registro).
  - `Core/Engines/PortableEngineDownloader.cs`: descarga portable directa de binarios oficiales (ZIP/EXE) a `bin/` con progreso y verificación SHA-256 sin permisos de administrador ni dependencia exclusiva de `winget` (usando `winget` solo como respaldo para suites pesadas como LibreOffice).
  - **Asistente de primer arranque (Onboarding rápido):** pantalla de 1 clic con *Pack Esencial rápido*, *Pack Completo* y *Omitir e instalar bajo demanda*, reabrible desde la pestaña `Motores`.
  - **Autoactualizador Git consciente del modo:** en modo Instalado soporta `Setup.exe /VERYSILENT /NORESTART` preservando `%AppData%\Recast` y `%LocalAppData%\Recast\bin`; en modo Portable realiza reemplazo atómico preservando siempre `portable.mode`, `data/` y `bin/`.
  - **Scripts de entrega autocontenidos (`--self-contained true` `win-x64`):**
    - `scripts/build-portable.ps1`: genera `dist/portable/` con `portable.mode` + `dist/Recast-Portable-0.3.1-win-x64.zip` (`41.21 MB`), con soporte `-IncludeEngines` para paquetes 100 % offline.
    - `scripts/build-setup.ps1`: genera staging autocontenido sin `portable.mode` + script **Inno Setup** (`PrivilegesRequired=lowest`, sin admin por defecto en `%LocalAppData%\Programs\Recast`, icono `recast.ico`, `-IncludeEngines` offline).
- **Sistema Multi-Tema en vivo (`v0.3.2`):** 9 temas curados (5 oscuros + 4 claros) con cambio instantáneo sin reiniciar y contraste WCAG AA verificado.
- **Fase 3 (`v0.4.0`):** Documentos/Ebooks (`LibreOffice`/`Pandoc`/`Calibre`) + Suite PDF Organizar y Optimizar + OCR local.
- **Fase 4 (`v0.5.0`) — Blindaje Fase 3 + Suite PDF: Convertir a PDF y desde PDF:**
  - **Blindaje Fase 3:** OCR portable con `--tessdata-dir` (priorizando `bin/tessdata/`), detección de `.traineddata` faltantes y descarga en 1 clic (`DownloadTrainedDataAsync`); limpieza automática de miniaturas temporales y `Bitmap` al volver/cerrar (`IDisposable`); verificación automatizada de cero HEX hardcodeados en `PdfSuiteView.axaml`, contraste WCAG AA ≥ 4.5:1 en los 9 temas e invariante `EngineCatalog` (sin SHA-256 fijo en URLs `latest`).
  - **Convertir a PDF (`Core/Pdf/ToPdf/PdfConvertToService.cs`):**
    - **Imágenes a PDF (nativo `PDFsharp` + pre-conversión `ImageMagick` para WEBP/HEIC/TIFF):** tamaño de página (`Ajustar`, `A4`, `Letter`), orientación (`Auto`, `Vertical`, `Horizontal`) y márgenes (`Sin margen`, `Pequeño`, `Grande`).
    - **Office a PDF:** `LibreOffice --headless` con perfil temporal aislado `-env:UserInstallation=...`.
    - **HTML a PDF:** prioriza **Microsoft Edge headless** (`msedge.exe --headless --disable-gpu --no-pdf-header-footer --print-to-pdf=...`) para archivo o carpeta web (`index.html`), con respaldo LibreOffice.
  - **Convertir desde PDF (`Core/Pdf/FromPdf/`):**
    - **PDF a JPG / PNG:** modo *Renderizar páginas* (`pdftoppm` 150/300/600 DPI y calidad JPG) y modo *Extraer imágenes incrustadas* (`pdfimages -png` o `-all`).
    - **PDF a Word (DOCX) y PowerPoint (PPTX):** `LibreOffice --headless` con filtros explícitos `--infilter=writer_pdf_import` y `--infilter=impress_pdf_import`.
    - **PDF a Excel (`.xlsx`) y PDF a Markdown (`.md`) — 100 % nativos (`UglyToad.PdfPig 0.1.16` + `DocumentFormat.OpenXml 3.5.1`):** reconstrucción espacial de encabezados (`#`/`##`), listas, tablas Markdown y hojas Excel válidas (por página o combinadas).
    - **PDF a PDF/A-2b:** `Ghostscript` (`-dPDFA=2 -dPDFACompatibilityPolicy=1 -sColorConversionStrategy=RGB`) con validación de metadatos XMP (`HasPdfAMetadata`).
  - Rutas PDF → `.md`/`.xlsx`/`.docx`/`.pptx`/`.png`/`.jpg` activadas también en el Convertidor Universal y en `PdfSuiteView` multi-tema.
- **Fase 5 (`v0.6.0`) — Suite PDF: Editar, Seguridad y Comparador:**
  - **Higiene de seguridad (`ProcessRunner`):** enmascaramiento automático de argumentos sensibles (`SensitiveArgumentIndices`) y limpieza de secretos (`SecretsToMask` → `******`) en historial de comandos, `stdout`, `stderr` y errores. Cero contraseñas en texto plano.
  - **Editar PDF (`Core/Pdf/Edit/PdfEditService.cs` — 100 % nativo `PDFsharp` + `SkiaSharp`):**
    - Rotar (90°/180°/270° por documento o rango), Numerar páginas (6 posiciones, 3 formatos, inicio, rango, tamaño, opacidad), Marca de agua (texto o imagen con opacidad real por píxel vía `SkiaSharp`, ángulo, mosaico/esquinas, capa encima o detrás), Recortar `/CropBox` (mm/pt respetando `/Rotate` 0°/90°/180°/270°), Formularios `AcroForm` (leer, rellenar y aplanar *flatten*) y Editor básico (texto, imágenes/sellos, rectángulos, resaltado y líneas).
  - **Seguridad PDF (`Core/Pdf/Security/`):**
    - **Proteger (AES-256 real) y Desbloquear (`PdfProtectionService`):** `QPDF` con `--encrypt ... 256` y permisos granulares; desbloqueo con `--password-file` temporal eliminado en `finally` (nunca simula AES-256 con RC4).
    - **Censura / Redacción permanente real (`PdfRedactionService`):** localización exacta con `PdfPig` + cajas manuales, destrucción del contenido subyacente por rasterización (300 DPI con `Poppler` o nativo `SkiaSharp`) manteniendo vectoriales las páginas no afectadas, y **verificación post-censura obligatoria con `PdfPig`** (0 fugas).
    - **Firma visual + criptográfica PKCS#7 / CMS (`PdfSignatureService`):** lienzo de dibujo a mano alzada en Avalonia o PNG transparente + firma real `/Sig` con `/ByteRange`, `X509CertificateLoader.LoadPkcs12FromFile` y `SignedCms` (`SHA-256`), más verificador integrado (`VerifyDigitalSignature`).
  - **Comparar 2 PDFs (`Core/Pdf/Compare/PdfCompareService.cs`):** diff textual LCS página por página 100 % nativo (`PdfPig`) con exportación `.md`/`.txt`, y vista visual lado a lado + overlay de diferencias de píxeles (`Poppler` + `SkiaSharp`).
  - **UI multi-tema (`PdfSuiteView`):** las 4 nuevas tarjetas activadas con 0 HEX hardcodeados (`DynamicResource`) y limpieza automática de bitmaps/cachés.
- **Auditoría técnica, de seguridad y estabilidad (`v0.6.1` — ver `AUDIT_REPORT.md`):**
  - **Seguridad PDF:** `PdfRedactionService` exige `Poppler` por defecto (sin degradación silenciosa) + sanea `/Info`, `/Metadata` (XMP), `/Outlines` y `/Annots` con verificación ampliada `PdfPig`; `PdfProtectionService` pasa contraseñas exclusivamente vía `@argsfile` / `--password-file` con ACL restringida al usuario actual y borrado seguro a ceros; `PdfSignatureService` corrige crash post-`Save` en firma visual, usa `ExcludeRoot` y añade validador independiente `ValidateSignedPdfStructure` (XREF objeto a objeto + `/ByteRange` 100 % + `SignedCms`).
  - **Estabilidad, Unicode y rendimiento:** corrección de `PdfCheckBoxField` sin `/AP` y check vectorial (sin tofu `□`) en `PdfEditService`; LCS optimizado con recorte prefijo/sufijo $O(N)$ y tope 1 MB en `PdfCompareService` (120 páginas en <100 ms); cierre de fugas temporales en `ArchiveConverter` (`intermediateTar`) y firmas dibujadas en `PdfSuiteView`.
  - **Procesos, Watch Folder y rutas hostiles:** `ProcessRunner.KillAllActiveProcesses()` en cierre de app; `WatchFolderService.WaitUntilFileStableAsync` con `FileShare.Read` + estabilidad de tamaño; `WindowsPathHelper.ToCliSafePath` probado con `[test] (copia) áñ.pdf`.
  - **Mantenibilidad y UI:** versión centralizada en `Directory.Build.props` + `AppVersionInfo` (leída también por `build-portable.ps1` y `build-setup.ps1`); `ScrollViewer` en todos los paneles de `PdfSuiteView.axaml` para DPI 125 % / 150 %.
- **Fase 6 (`v0.9.0-rc1`) — Flujos de trabajo (Workflows encadenados), `SHA256SUMS.txt` y `README.md`:**
  - **Motor de Flujos (`Core/Workflows/`):** recetas JSON en `%AppData%\Recast\workflows\` (Instalado) o `data/workflows/` (Portable) con importación/exportación `.json`; encadenamiento mixto (Convertidor Universal + Suite PDF); `WorkflowValidator` con comprobación previa de compatibilidad entre pasos y motores faltantes; `WorkflowEngine` con carpeta temporal aislada borrada garantizadamente en `finally`, progreso paso a paso (`Paso X/Y`), `CancellationToken`, y **regla estricta de cero contraseñas en JSON** (saneamiento en `WorkflowStore.SanitizeForPersistence`, credenciales solo en memoria).
  - **4 plantillas integradas:** *Entrega profesional PDF*, *Documento confidencial*, *Digitalización buscable* y *Archivado oficial PDF/A*.
  - **UI `WorkflowsView` multi-tema:** constructor visual en 2 columnas (`ScrollViewer` DPI 125 % / 150 %, 0 HEX hardcodeados verificados por xUnit), *drag & drop*, instalación de motores faltantes en 1 clic y asignación opt-in al **Watch Folder** (`AppSettings.WatchFolderWorkflowId`, desactivada por defecto).
  - **Empaquetado, Checksums y Auto-Updater:** `scripts/build-portable.ps1` y `scripts/build-setup.ps1` generan `dist/SHA256SUMS.txt`; `GitSelfUpdateService` verifica descargas contra `SHA256SUMS.txt` y está validado por tests para preservar siempre `workflows/`, `config/` y `bin/` en actualización y rollback.
  - **`README.md` final en español:** guía de usuario sin admin (`Setup.exe` + ZIP Portable), verificación `Get-FileHash`, nota honesta sobre Windows SmartScreen, tabla de formatos/motores y compilación local.

---

- **Correcciones reales en Windows (`dev`, post-`v1.0.0` — `01_SPEC_CORRECCIONES_RECAST.md`):**
  1. **Cero ventanas CMD visibles:** `ProcessRunner.cs` añade `WindowStyle = ProcessWindowStyle.Hidden` + cierre inmediato de `StandardInput` (evita bloqueos interactivos); `GitSelfUpdateService.cs` añade `-WindowStyle Hidden`; `EngineDiscoveryService.InstallWithWingetAsync` añade `--silent --disable-interactivity`.
  2. **LibreOffice PDF → Word (`DOCX`) y Office silencioso:** `EngineCatalog` prioriza `soffice.com` sobre `soffice.exe` + `ResolveSilentSofficePath`, flags completos `--headless --nologo --nodefault --nofirststartwizard --norestore`, URI `file:///` validado y verificación estricta `Length > 0` (probado real con PDF complejo de `qa-samples` → `.docx` de 5,90 MB).
  3. **Ghostscript, Poppler (`pdftoppm`) y 7-Zip completo:** `EngineDiscoveryService` sube `maxDepth` de `3` a `6` (detectando `bin\poppler\poppler-26.09.0\Library\bin\pdftoppm.exe`); Ghostscript añade descarga oficial directa desde `ArtifexSoftware/ghostpdl-downloads` (`gs*w64.exe`) extraída portably sin admin vía `7z`/`7za`; 7-Zip prioriza `7z.exe`/`7za.exe` sobre `7zr.exe` y muestra errores reales en la UI de Motores. **11/11 motores listos en este equipo.**
  4. **Matriz de conversiones reales (63/63 OK, 0 fallos sobre `qa-samples`):**
     - *Vídeo/Audio (`FFmpeg`):* `-vn` en todos los destinos de audio (corrige crash por carátula incrustada en MP3 con guion inicial `-Dame Da Ne-...mp3`), `-pix_fmt yuv420p` + escala par para H.264, y aviso claro cuando el vídeo no tiene subtítulos. Probados: `MP4 (200 MB japonés ⧸) → MKV/MOV/AVI/WMV/GIF/WEBP/MP3/WAV/OPUS`, `MP3 → FLAC/OGG/OPUS/M4A/WMA/AIFF`, `WAV → MP3`.
     - *Imágenes (`ImageMagick`):* `-resize 256x256>` antes de generar `.ico` y `-delete 1--1` al convertir `.ico`/`.gif`/`.tiff` multi-frame a salida única. Probados: `PNG (tildes) → WEBP/JPG/AVIF/TIFF/BMP/ICO/TGA/PDF`, `ICO → PNG/WEBP`.
     - *Documentos/Ebooks (`LibreOffice` + `Pandoc` + `Edge` + `Calibre`):* `MD/RST/TEX → PDF` vía `Pandoc → HTML → Edge headless`, `-t plain` para Pandoc `.txt`, separación de `.doc` heredado. Probados: `DOCX/XLSX/PPTX/MD/HTML/EPUB`.
     - *Datos estructurados (nativo) y Archivos (`7-Zip`):* retirado `.zst` no soportado por 7-Zip estándar. Probados: `JSON/CSV → YAML/TOML/XML/JSON/TSV`, `ZIP → 7Z/TAR/GZ/BZ2/XZ`.
     - *Suite PDF real:* `PDF → DOCX/PPTX` (LibreOffice `soffice.com`), `PDF → MD/XLSX` (nativo), `PDF → PNG` (Poppler), `Comprimir Balanced` (`6,27 → 4,68 MB`, Ghostscript), `PDF/A-2b` (Ghostscript XMP), `Reparar XREF` + `Proteger AES-256 (@argsfile)` + `Desbloquear` (QPDF), `Censura 300 DPI` (Poppler + `PdfPig` 0 fugas).
  5. **Selector de temas sin scrollbar innecesario:** `MainWindow.axaml` rediseñado en cuadrícula simétrica **3×3** (`Width="560"`) con `FlyoutPresenterTheme` (`ScrollViewer.VerticalScrollBarVisibility="Disabled"`).

---

## 2. Qué queda pendiente
- Probar el autoactualizador integrado (`v1.0.0` → `v1.0.1`) y revisar `02_SPEC_APUNTES_A_MARKDOWN_IA.md` para la siguiente iteración en `dev`.

---

## 3. Decisiones técnicas tomadas
- **Cero requisitos previos en Windows destino:** publicación por defecto con `--self-contained true -r win-x64 -p:PublishSingleFile=true` para que Recast funcione en cualquier Windows 10/11 recién formateado sin instalar .NET 10 Runtime.
- **Separación estricta de datos Instalado vs. Portable:** centralizada en `AppRuntimeEnvironment` y consumida por `JsonSettingsStore`, `EngineDiscoveryService` y `GitSelfUpdateService`.
- **Regla estricta de Git:** `.gitignore` bloquea `dist/`, `release/`, `packaging/engines-cache/`, `Setup.exe`, ZIPs portables y binarios de motores.

---

## 4. Tabla de Puntos de retorno (Checkpoints)

| Tag / Checkpoint | Rama | Qué funciona y está verificado en este punto | Cómo volver atrás de forma segura |
|---|---|---|---|
| `v0.1.0` | `main` | Gobernanza inicial completa (`.gitignore`, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`), repositorio limpio sin código de app. | `git checkout v0.1.0` / `git switch -c recuperacion-v0.1.0 v0.1.0` |
| `v0.2.0` | `main` | Fase 1 base: app Avalonia 11 (.NET 10) Estudio Grafito, rutas I/O, Watch Folder, Motores (`winget`), Autoactualizador Git, 24/24 tests. | `git checkout v0.2.0` / `git switch -c recuperacion-v0.2.0 v0.2.0` |
| `v0.2.1` | `main` | Rebrand a **Recast** (`Recast.exe`), icono propio (`recast.ico`/`recast-logo.png`), interfaz simplificada con iconos vectoriales y repositorio público `fabi799/Recast`. | `git checkout v0.2.1` / `git switch -c recuperacion-v0.2.1 v0.2.1` |
| `v0.3.0` | `main` | Fase 2: detección real por firma/MIME, Verificador de compatibilidad, cola concurrente, convertidor nativo `JSON/YAML/TOML/XML/CSV/TSV`, wrappers `7z`, `ImageMagick` y `FFmpeg`, 44/44 tests. | `git checkout v0.3.0` / `git switch -c recuperacion-v0.3.0 v0.3.0` |
| `v0.3.1` | `main` | **Portabilidad total y «Instalar y usar»:** `AppRuntimeEnvironment` (Instalado vs. Portable con `portable.mode`), descarga portable directa de motores + Onboarding en 1 clic, autoactualizador consciente del modo, scripts autocontenidos `build-portable.ps1` + `build-setup.ps1` (`-IncludeEngines`), 49/49 tests xUnit y `.exe`/`.zip` autocontenidos verificados. | `git checkout v0.3.1` / `git switch -c recuperacion-v0.3.1 v0.3.1` |
| `v0.3.2` | `main` | **9 Temas curados en vivo (5 oscuros + 4 claros):** *Estudio Grafito*, *Taller Braun*, *Flexoki Papel*, *Flexoki Tinta*, *Gruvbox Tierra*, *Everforest Bosque*, *Nord Ártico*, *Prensa Editorial* y *Rosé Pine Alba*, cambio instantáneo sin reinicio, persistencia y 52/52 tests xUnit (WCAG AA verificado). | `git checkout v0.3.2` / `git switch -c recuperacion-v0.3.2 v0.3.2` |
| `v0.4.0` | `main` | **Fase 3 completa:** Documentos/Ebooks (`LibreOffice`/`Pandoc`/`Calibre`) + **Suite PDF Organizar y Optimizar** (Unir, Dividir, Extraer/Eliminar, Organizador visual drag & drop, Escaneo a PDF, Comprimir 3 niveles, Reparar XREF y OCR local multilingüe), 66/66 tests xUnit y `Recast.exe` v0.4.0 verificado. | `git checkout v0.4.0` / `git switch -c recuperacion-v0.4.0 v0.4.0` |
| `v0.5.0` | `main` | **Fase 4 completa + blindaje Fase 3:** OCR portable `--tessdata-dir` + descarga idiomas, limpieza miniaturas, Imágenes/Office/Edge HTML a PDF, PDF a JPG/PNG (render + extraer incrustadas), PDF a DOCX/PPTX (`--infilter`), PDF a XLSX/Markdown nativo (`PdfPig` + `OpenXml`), PDF/A-2b (`Ghostscript`), 75/75 tests xUnit y `Recast.exe` v0.5.0 verificado. | `git checkout v0.5.0`<br>`git switch -c recuperacion-v0.5.0 v0.5.0`<br>`git checkout dev; git reset --hard v0.5.0` |
| `v0.6.0` | `main` | **Fase 5 completa (Editar, Seguridad y Comparador):** enmascaramiento de secretos en `ProcessRunner`, Editar PDF nativo (Rotar, Numerar, Marca de agua texto/imagen, Recortar `/CropBox` con `/Rotate`, AcroForm + flatten, Editor básico), Seguridad (QPDF AES-256 + `--password-file`, censura permanente real verificada con `PdfPig`, firma visual + PKCS#7 `/ByteRange`), Comparador textual/visual, 86/86 tests xUnit (0 advertencias) y `Recast.exe` v0.6.0 verificado. | `git checkout v0.6.0`<br>`git switch -c recuperacion-v0.6.0 v0.6.0`<br>`git checkout dev; git reset --hard v0.6.0` |
| `v0.6.1` | `main` | **Auditoría integral de seguridad y estabilidad (`AUDIT_REPORT.md`):** `@argsfile` con ACL + borrado seguro en QPDF, redacción sin degradación silenciosa + saneo de metadatos/XMP/marcadores/anotaciones, validador XREF+`/ByteRange`+PKCS#7, fix `ApplyVisualSignatureAsync` y `PdfCheckBoxField`, LCS 120 pág. (<100 ms), `WatchFolder` con bloqueo `FileShare.Read` + estabilidad de tamaño, `KillAllActiveProcesses`, `Directory.Build.props` SSOT, `ScrollViewer` DPI 125%/150%, 96/96 tests xUnit (0 advertencias) y `Recast.exe` v0.6.1 verificado. | `git checkout v0.6.1`<br>`git switch -c recuperacion-v0.6.1 v0.6.1`<br>`git checkout dev; git reset --hard v0.6.1` |
| `v0.9.0-rc1` | `main` | **Fase 6 completa (Release Candidate):** Motor de **Flujos encadenados** (`Core/Workflows`), 4 plantillas integradas, cero contraseñas en JSON, UI `WorkflowsView` multi-tema (0 HEX hardcodeados) + asignación opt-in a Watch Folder, `SHA256SUMS.txt` automático en scripts + verificación en `GitSelfUpdateService`, `README.md` final en español, **103/103 tests xUnit** (0 advertencias) y paquete portable autocontenido + smoke test verificados. | `git checkout v0.9.0-rc1`<br>`git switch -c recuperacion-v0.9.0-rc1 v0.9.0-rc1`<br>`git checkout dev; git reset --hard v0.9.0-rc1` |
| `v1.0.0` | `main` | **Versión definitiva `v1.0.0`:** Convertidor Universal + Suite PDF completa + Flujos encadenados + 9 temas + Portabilidad total + Autoactualización Git con verificación `SHA256SUMS.txt`. **103/103 pruebas xUnit** (0 advertencias), `Recast-Setup-1.0.0.exe` (Inno Setup 6.7.3) + `Recast-Portable-1.0.0-win-x64.zip` + `SHA256SUMS.txt` generados y borrador de Release en GitHub listo. | `git checkout v1.0.0`<br>`git switch -c recuperacion-v1.0.0 v1.0.0`<br>`git checkout dev; git reset --hard v1.0.0` |
| `v1.0.1` | `main` | **Parche de estabilidad real en Windows:** 0 ventanas CMD (`WindowStyle.Hidden` + `StandardInput` cerrado), LibreOffice `soffice.com` silencioso (`PDF→DOCX` 5,90 MB), Ghostscript `10.08.1` portable sin admin, Poppler detectado a profundidad 6 (`Library\bin`), 7-Zip completo, **63/63 conversiones reales OK** (`qa-samples`), selector de temas 3×3 sin scrollbar, **104/104 pruebas xUnit** y Release `v1.0.1` publicada en GitHub con `Setup.exe`, ZIP Portable y `SHA256SUMS.txt`. | `git checkout v1.0.1`<br>`git switch -c recuperacion-v1.0.1 v1.0.1`<br>`git checkout dev; git reset --hard v1.0.1` |
