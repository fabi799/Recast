# PROJECT_SPEC.md — Especificación Viva del Proyecto

**Proyecto:** **Recast** — Convertidor Universal + Suite PDF Local (Windows)  
**Estado:** Fase 2 + Portabilidad total (`v0.3.1`) — Stack y Dirección Visual APROBADOS + Entrega «Instalar y usar»

---

## 1. Visión del producto y principios
Aplicación de escritorio nativa para Windows compilable a `.exe`, **100 % local y offline** para todas las operaciones sobre archivos (sin servidores externos, sin nube, sin telemetría), que une:
1. Un **Convertidor Universal de Archivos** con detección real por firma/MIME y máxima compatibilidad de formatos.
2. Una **Suite PDF completa** que cubre todas las categorías de iLovePDF usando motores locales gratuitos y librerías nativas.
3. **Gestión definida y persistente de rutas de entrada/salida**, *Watch Folder*, política anticolisión no destructiva, cola concurrente y gestor de motores locales con instalación en un clic vía `winget`.
4. **Autoactualización integrada desde Git** (estrictamente bajo demanda del usuario, segura, reversible y con registro técnico transparente).

---

## 2. Decisiones aprobadas por el usuario

### 2.1 Stack técnico (`APROBADO — Opción A`)
- **C# / .NET 10 + Avalonia UI `11.3.24`** (`CommunityToolkit.Mvvm 8.4.2`, GPU Skia, `xUnit`).
- Compilación directa a `.exe` nativo en Windows (`dist/portable/ConversorUniversal.exe`) y soporte de instalador Windows.
- Soporte nativo de rutas largas (`\\?\`), `FileSystemWatcher`, certificados `.p12`/`.pfx` (`X509Certificate2`) y datos estructurados.

### 2.2 Dirección visual (`APROBADO — Propuesta 3: Estudio Grafito / Sala de Montaje`)
Política estricta: **cero estética genérica de IA** (prohibidos fondos azul oscuro con degradados morado/cian neón, resplandores *glow* o acentos azules por defecto de Fluent).

- **Paleta HEX oficial (contraste AA/AAA verificado):**
  - Fondo ventana (`BgCanvas`): `#141413`
  - Superficie panel (`BgSurface`): `#1E1E1C`
  - Superficie elevada / inputs (`BgElevated`): `#282825`
  - Borde estructural (`BorderDefault`): `#383834` | Borde activo (`BorderStrong`): `#52524C`
  - Texto principal (`TextPrimary`): `#F2F1EC` (AAA ~16.2:1)
  - Texto secundario (`TextSecondary`): `#A8A69E` (AA/AAA ~7.5:1)
  - Acento principal (`AccentAmber`): `#E09F3E` (AAA ~7.9:1 sobre `#1E1E1C`) | Hover `#EBB158` | Pressed `#C98B2E` | Texto sobre botón `#141413` (AAA ~8.7:1)
  - Estados semánticos sobre `#1E1E1C`: Éxito `#4ADE80`, Advertencia `#FBBF24`, Error `#F87171`, Info `#93C5FD`.
- **Tipografía:** UI `Inter` (embebida vía `Avalonia.Fonts.Inter`, `tabular-nums`) + Monoespaciada `JetBrains Mono, Cascadia Mono, Consolas, monospace`.
- **Iconografía y detalles:** Trazos nítidos `1.5px`, bordes `1px`, radios controlados `4px–6px`, indicadores LED sólidos de `6px` sin *glow* para *Watch Folder* y estado de motores.
- **Estructura de navegación:** Layout de 3 paneles estilo estudio:
  - Cabecera superior persistente de **Rutas Entrada/Salida** siempre visible.
  - Izquierda: Rail/selector de secciones (`Convertidor`, `Suite PDF`, `Flujos`, `Motores`, `Actualizaciones`).
  - Centro: Área de trabajo principal.
  - Derecha/Abajo plegable: Inspector y Registro Técnico (comandos ejecutados, eventos *Watch Folder* y logs `stdout`/`stderr`).

---

## 3. Mapa de formatos y motores locales

### 3.1 Suite PDF completa (100 % local)
| Categoría | Funcionalidades | Motores / Librerías locales |
|---|---|---|
| **1. Organizar PDF** | Unir (reordenando), Dividir (rangos, cada N, sueltas), Eliminar/Extraer páginas, Organizador visual (miniaturas drag & drop, rotar, borrar), Escaneo/fotos a PDF (recorte, enderezado, contraste) | `qpdf`, `PDFium`/`Poppler`, `ImageMagick`, librería PDF nativa |
| **2. Optimizar PDF** | Comprimir (3 niveles: extrema, equilibrada, alta calidad), Reparar (reconstrucción XREF), OCR PDF local con selección de idioma | `Ghostscript`, `qpdf`, `Tesseract` / `OCRmyPDF` |
| **3. Convertir a PDF** | Imágenes (JPG, PNG, WEBP, TIFF, HEIC) con tamaño/orientación/márgenes; Word (DOC/DOCX/ODT), PowerPoint (PPT/PPTX/ODP), Excel (XLS/XLSX/ODS), HTML a PDF | `ImageMagick`, librería PDF nativa, `LibreOffice --headless`, motor HTML local |
| **4. Convertir desde PDF** | PDF a JPG/PNG (DPI configurable o extraer imágenes incrustadas), PDF a DOCX, PDF a PPTX, PDF a XLSX (extracción de tablas), PDF a PDF/A, PDF a Markdown (`.md`) limpio | `Poppler` (`pdftoppm`, `pdfimages`), `Ghostscript` (PDF/A), `LibreOffice --headless`, `Pandoc`, extractor nativo de estructura/tablas |
| **5. Editar PDF** | Rotar (individual/bloque), Números de página (posición, formato, fuente, rango), Marca de agua (texto/imagen, opacidad, ángulo, capa), Recortar márgenes, Editor básico y Formularios PDF (texto, imágenes, formas, anotaciones, rellenar campos) | Librería PDF nativa + renderizador `PDFium`/Skia |
| **6. Seguridad PDF** | Desbloquear (contraseña conocida/restricciones), Proteger (AES-256 + permisos), Firmar (visual + certificado `.p12`/`.pfx`), Censurar/Redactar de forma real y permanente (eliminación del contenido subyacente), Comparar 2 PDFs (lado a lado + diff textual) | `qpdf`, librería PDF nativa + criptografía `.p12`/`.pfx`, `Poppler`/`PDFium` |
| **7. Flujos de trabajo** | Recetas reutilizables encadenando operaciones PDF y de conversión (ej. *Unir → Comprimir → Numerar → Proteger*) | Motor de Workflows local (recetas en JSON) |

### 3.2 Convertidor Universal de Archivos
Enrutador modular con detección real por firma/magic bytes y MIME (no solo por extensión):

| Categoría | Formatos soportados | Motor local |
|---|---|---|
| **1. Vídeo** | MP4, MKV, WEBM, MOV, AVI, WMV, FLV, TS, M4V, GIF, WebP animado; extracción de audio y subtítulos (SRT, ASS, VTT); *remux* rápido sin recodificar (`-c copy`) | `FFmpeg` (`ffmpeg`, `ffprobe`) |
| **2. Audio** | MP3, WAV, FLAC, M4A/AAC, OGG, OPUS, AIFF, ALAC, WMA | `FFmpeg` |
| **3. Imágenes y gráficos** | JPG, PNG, WEBP, AVIF, HEIC/HEIF, TIFF, BMP, GIF, ICO, TGA, PSD; rasterizado SVG; conversión desde RAW (DNG, CR2, NEF, ARW) | `ImageMagick` (`magick`) |
| **4. Documentos y Ebooks** | DOCX, DOC, RTF, ODT, XLSX, ODS, PPTX, ODP, MD, HTML, TXT, RST, LaTeX, EPUB, MOBI, AZW3, FB2 | `LibreOffice --headless`, `Pandoc`, `Calibre CLI` (`ebook-convert`, opcional) |
| **5. Datos estructurados** | JSON, YAML, TOML, XML, CSV, TSV | **100 % nativo en código** (sin binarios externos) |
| **6. Archivos comprimidos** | Reempaquetado entre ZIP, 7Z, TAR, GZ, BZ2, XZ, ZST; extracción/conversión desde RAR | `7-Zip` (`7z`) |

---

## 4. Rutas de entrada/salida, cola, motores y autoactualización

### 4.1–4.4 Rutas I/O, Cola y Gestor de Motores
- **Entrada predeterminada persistente:** carpeta fija configurable; selector abre ahí; botón de carga rápida de toda la carpeta; **Watch Folder** opcional con debounce y filtrado de archivos temporales; arrastrar y soltar archivos o carpetas completas.
- **Salida predeterminada persistente:** siempre visible y editable en la UI; 3 modos en un clic: (1) Carpeta fija (con subcarpetas opcionales por formato o fecha), (2) Misma carpeta que el original, (3) Carpeta puntual para el lote actual.
- **Anticolisión segura:** por defecto nunca sobrescribe ni borra originales (renombrado secuencial); omitir o sobrescribir solo bajo opción explícita (y nunca sobrescribir el mismo archivo original de entrada).
- **Cola concurrente:** ejecución en segundo plano sin bloquear UI, progreso individual y global, pausa/cancelación, botón «Abrir carpeta destino» y visor desplegable de comando ejecutado + log técnico.
- **Pestaña «Motores»:** descubre binarios en (1) carpeta `bin/` portable junto al `.exe`, (2) `PATH` del sistema, y (3) rutas estándar de Windows; muestra qué categorías desbloquea cada motor y permite instalar faltantes en un clic mediante `winget`.

### 4.5 Autoactualización desde Git (integrada en la app)
Módulo dedicado en `ConversorUniversal.Core/Updates` y pestaña **«Actualizaciones»** en la UI:
- **Principio de privacidad y ahorro de cuota:** estrictamente bajo demanda del usuario por defecto (`CheckOnStartup = false`, activable opcionalmente). Nunca envía archivos ni telemetría.
- **Modo 1 — `GitLocalBuild` (Repositorio Git local + compilación segura):**
  - Autodetecta o permite configurar la ruta del repositorio Git local, la URL remota (`origin` por defecto) y la rama estable (`main`) / tags semánticos (`v*`).
  - Al pulsar «Buscar actualizaciones»: ejecuta `git fetch --tags <remote> <branch>`, compara la versión actual (`v0.2.0`) contra el último tag semántico `v*` o `origin/<branch>`, y muestra el changelog (`git log --oneline`) y el comando ejecutado.
  - Al pulsar «Actualizar y reiniciar»: bloquea si existen trabajos activos en cola o cambios sin confirmar (`git status --porcelain`), prepara staging en `%LOCALAPPDATA%\ConversorUniversal\update-staging\`, compila el `.exe` con `dotnet publish -c Release -r win-x64`, respalda los binarios actuales en `%LOCALAPPDATA%\ConversorUniversal\backups\<version>\` y lanza `update-swap.ps1` para realizar el reemplazo atómico y relanzar la app.
- **Modo 2 — `GitHubRelease` (Releases de repositorio Git sin requerir `.NET SDK`):**
  - Consulta el último release/tag del repositorio Git configurado (API de GitHub Releases o `git ls-remote --tags`), descarga el asset `.exe`/`.zip` en staging, respalda la versión anterior y aplica el reemplazo atómico con reinicio.
- **Reversión (*Rollback*):** lista los backups locales disponibles y permite volver a una versión anterior en un clic.
- **Consciente del modo (Instalado vs. Portable):** en modo Instalado ejecuta actualización silenciosa si el release provee `Setup.exe` (respetando `%AppData%\Recast` y `%LocalAppData%\Recast\bin`); en modo Portable reemplaza binarios de forma atómica preservando siempre `portable.mode`, `data/` y `bin/`.

### 4.6 Portabilidad total, empaquetado «instalar y usar» y Onboarding
- **Cero requisitos previos en el PC destino:** toda publicación de entrega se compila como **autocontenida (`--self-contained true` para `win-x64`)** para ejecutarse en cualquier Windows 10/11 recién formateado sin instalar .NET 10 Runtime ni configurar `PATH`.
- **Detección automática de modo (`AppRuntimeEnvironment`):**
  - **Modo Instalado** (sin marcador `portable.mode`): configuración, workflows y logs en `%AppData%\Recast\`; motores descargados en `%LocalAppData%\Recast\bin\`; nunca se escriben datos de usuario dentro de la carpeta del ejecutable.
  - **Modo Portable** (presencia de `portable.mode` junto a `Recast.exe`): configuración (`data/config/`), workflows (`data/workflows/`), logs (`data/logs/`), backups (`data/updates/`) y motores (`bin/`) viven en rutas relativas junto al `.exe`, sin rastro en `%AppData%` ni en el Registro (apto para pendrive USB).
- **Dos entregables oficiales desde `scripts/`:**
  1. `scripts/build-setup.ps1`: genera instalador **Inno Setup** (`Recast-Setup-<ver>.exe`) sin exigir permisos de administrador por defecto (`%LocalAppData%\Programs\Recast`, opción todos los usuarios), icono `recast.ico`, accesos directos opcionales y desinstalador limpio. Acepta `-IncludeEngines` para incrustar binarios desde `packaging/engines-cache/` (instalador 100 % offline).
  2. `scripts/build-portable.ps1`: genera carpeta autocontenida con `portable.mode` + `dist/Recast-Portable-<ver>-win-x64.zip`. Acepta `-IncludeEngines`.
- **Descarga portable directa de motores + Asistente de primer arranque (Onboarding):**
  - `PortableEngineDownloader` descarga compilaciones portables oficiales (ZIP) directamente a `bin/` sin permisos de administrador ni depender solo de `winget` (usando `winget` solo como respaldo para suites pesadas como LibreOffice).
  - En el primer arranque, si faltan motores esenciales, ofrece 3 perfiles en 1 clic: *Pack Esencial rápido*, *Pack Completo* y *Omitir e instalar bajo demanda*.
- **Regla estricta de Git:** `dist/`, `release/`, `packaging/engines-cache/`, `Setup.exe`, ZIPs portables y binarios de motores nunca entran en Git.

---

## 5. Arquitectura de carpetas
```text
Conversor Universal/
├── AGENTS.md / PROJECT_SPEC.md / HANDOFF.md / .gitignore
├── ConversorUniversal.sln
├── scripts/
│   ├── dev.ps1
│   ├── check.ps1
│   ├── build-portable.ps1
│   └── build-installer.ps1
├── src/
│   ├── ConversorUniversal.Core/
│   │   ├── Settings/           # Configuración persistente JSON y modo portable
│   │   ├── Paths/              # Rutas largas Windows (\\?\), anticolisión, modos I/O, Watch Folder
│   │   ├── Engines/            # Descubrimiento (bin/, PATH, estándar), winget, ProcessRunner
│   │   ├── Updates/            # Autoactualizador desde Git (GitLocalBuild, GitHubRelease, Rollback)
│   │   ├── Detection/          # [Fase 2] Detección real por magic bytes / MIME
│   │   ├── Queue/              # [Fase 2] Cola concurrente, progreso, cancelación, logs
│   │   ├── Converters/         # [Fases 2-3] StructuredData, Video, Audio, Image, Document, Archive
│   │   ├── Pdf/                # [Fases 3-5] Organize, Optimize, ToPdf, FromPdf, Edit, Security
│   │   └── Workflows/          # [Fase 6] Motor de recetas encadenadas
│   ├── ConversorUniversal.App/ # UI nativa Avalonia 11.3.24 (Themes/EstudioGrafito, ViewModels, Views)
│   └── ConversorUniversal.Tests/
└── bin/                        # (Ignorado en Git) Binarios externos portables opcionales
```

---

## 6. Plan incremental por fases (cada hito = checkpoint verificable en `main`)
1. **Fase 0 (`v0.1.0`) — Gobernanza y diseño:** Git (`main`/`dev`), `.gitignore`, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`, auditoría del entorno y aprobación de dirección visual + stack.
2. **Fase 1 (`v0.2.0`) — Esqueleto Estudio Grafito, rutas I/O, Motores y Autoactualizador Git:** Solución `.NET 10` + Avalonia `11.3.24` compilable a `.exe`, tokens **Estudio Grafito**, navegación 3 paneles, barra persistente I/O, *Watch Folder*, drag & drop, anticolisión, pestaña **Motores** (`bin/` + `PATH` + rutas Windows + `winget`) y pestaña **Actualizaciones** (autoactualización desde Git + rollback).
3. **Fase 2 (`v0.3.0`) — Cola concurrente, detección MIME y Convertidor Nativo + Multimedia:** Detección real por firma, cola concurrente con logs/comandos, datos estructurados nativos (JSON/YAML/TOML/XML/CSV/TSV), archivos comprimidos (`7z`), imágenes/RAW/SVG (`ImageMagick`), vídeo y audio (`FFmpeg` + remux `-c copy` + subtítulos).
4. **Fase 3 (`v0.4.0`) — Documentos/Ebooks + Suite PDF (Organizar y Optimizar):** `LibreOffice`/`Pandoc`/`Calibre`; PDF Unir, Dividir, Eliminar/Extraer, Organizador visual por miniaturas, Escaneo/fotos a PDF, Comprimir (3 niveles), Reparar y OCR local.
5. **Fase 4 (`v0.5.0`) — Suite PDF (Convertir a PDF y desde PDF):** Imágenes/Office/HTML a PDF; PDF a JPG/PNG (DPI o imágenes incrustadas), DOCX, PPTX, XLSX/tablas, PDF/A y Markdown limpio.
6. **Fase 5 (`v0.6.0`) — Suite PDF (Editar, Seguridad y Comparador):** Rotar, numeración, marca de agua, recorte, editor básico y formularios; desbloquear, proteger AES-256, firmar (visual + `.p12`/`.pfx`), censura/redacción permanente real y comparador de 2 PDFs.
7. **Fase 6 (`v1.0.0`) — Flujos de trabajo (Workflows) y entrega `.exe` final:** Constructor/ejecutor de recetas reutilizables, pruebas integrales de rutas largas/tildes/espacios en Windows, compilación `.exe` portable e instalador Windows.
