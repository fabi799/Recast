# PROJECT_SPEC.md — Especificación Viva del Proyecto

**Proyecto:** Conversor Universal + Suite PDF Local (Windows)  
**Estado:** Fase 0 — Gobernanza inicial y propuestas de diseño/stack (`PENDIENTE DE APROBACIÓN`)

---

## 1. Visión del producto y principios
Aplicación de escritorio nativa para Windows compilable a `.exe`, **100 % local y offline** (sin servidores externos, sin nube, sin telemetría), que une:
1. Un **Convertidor Universal de Archivos** con detección real por firma/MIME y máxima compatibilidad de formatos.
2. Una **Suite PDF completa** que cubre todas las categorías de iLovePDF usando motores locales gratuitos y librerías nativas.
3. **Gestión definida y persistente de rutas de entrada/salida**, *Watch Folder*, política anticolisión no destructiva, cola concurrente y gestor de motores locales con instalación en un clic vía `winget`.

---

## 2. Decisiones pendientes de aprobación del usuario

### 2.1 Stack técnico (`PENDIENTE DE APROBACIÓN`)
Auditoría del entorno local: `.NET SDK 10.0.404` (`Microsoft.WindowsDesktop.App 10.0.15`), `Edge WebView2 Runtime` y `winget v1.30.320` están instalados; `Node.js`, `Rust` (`rustc`/`cargo`) y `Visual Studio C++ Build Tools` (MSVC) **no** están instalados actualmente.

- **Opción A (Recomendada para este entorno): C# / .NET 10 + Avalonia UI 11**
  - Compila a `.exe` nativo (portable single-file y/o instalador NSIS/MSI) inmediatamente con el SDK ya instalado.
  - Renderizado acelerado por GPU (Skia) con control estético total, fuentes embebidas y excelente rendimiento para miniaturas PDF.
  - Soporte nativo maduro en Windows para rutas largas (`\\?\`), `FileSystemWatcher`, certificados digitales `.p12`/`.pfx` (`X509Certificate2`) y datos estructurados (`System.Text.Json`, `YamlDotNet`, `Tomlyn`, `System.Xml.Linq`, `CsvHelper`).
- **Opción B (Stack original): Tauri v2 (Rust + React/TypeScript + CSS moderno)**
  - Viable tras instalar previamente vía `winget` (y reiniciar sesión): `OpenJS.NodeJS.LTS`, `Rustlang.Rustup` y `Microsoft.VisualStudio.2022.BuildTools` (workload C++ Desktop, ~5–6 GB).

### 2.2 Dirección visual (`PENDIENTE DE APROBACIÓN`)
Política estricta: **cero estética genérica de IA** (prohibidos fondos azul oscuro con degradados morado/cian neón, resplandores *glow* o tarjetas flotantes sin jerarquía).

#### Propuesta 1: «Taller Braun / Instrumento Técnico» *(Claro táctil industrial)*
- **Paleta HEX (contraste AA/AAA):**
  - Fondo ventana (`bg-canvas`): `#F3F2EE`
  - Superficie panel (`bg-surface`): `#FFFFFF`
  - Superficie secundaria / rail (`bg-subtle`): `#E8E6DF`
  - Borde estructural (`border-default`): `#D0CDC3` | Borde fuerte (`border-strong`): `#A8A498`
  - Texto principal (`text-primary`): `#181816` (AAA ~16.5:1 sobre `#F3F2EE`)
  - Texto secundario (`text-secondary`): `#57554E` (AA/AAA ~6.8:1)
  - Acento principal (`accent-signal`): `#D9480F` (naranja señal industrial) | Botón primario fondo `#C23E0A` con texto `#FFFFFF` (AA ~5.6:1)
  - Estados semánticos sobre `#FFFFFF`: Éxito `#1B7A43` (AA), Advertencia `#9A6700` (AA), Error `#C92A2A` (AA), Info `#1D5FA7` (AA).
- **Tipografía:** UI `IBM Plex Sans` (con `tabular-nums`) + Mono `IBM Plex Mono`.
- **Iconografía:** Trazo uniforme 1.5px (Lucide/Phosphor Regular), etiquetas de formato tipo chapa troquelada en mono mayúsculas.
- **Navegación:** Rail izquierdo compacto (220px, colapsable a 64px: `Convertidor`, `Suite PDF`, `Flujos`, `Cola e Historial`, `Motores`) + barra superior persistente de rutas I/O + cajón inferior plegable de progreso/logs.

#### Propuesta 2: «Prensa Editorial / Papel de Archivo» *(Claro editorial cálido)*
- **Paleta HEX (contraste AA/AAA):**
  - Fondo ventana (`bg-canvas`): `#FAF8F5`
  - Superficie panel (`bg-surface`): `#FFFFFF`
  - Superficie secundaria (`bg-subtle`): `#F1EDE6`
  - Borde hairline (`border-default`): `#DDD7CC` | Borde fuerte (`border-strong`): `#B8B0A2`
  - Texto principal (`text-primary`): `#1C1917` (AAA ~16.8:1)
  - Texto secundario (`text-secondary`): `#57534E` (AAA ~7.2:1)
  - Acento principal (`accent-editorial`): `#14532D` (verde imprenta profundo, AAA ~9.1:1) con fondo suave `#E6F2EC`
  - Acento puntual PDF/alertas (`accent-crimson`): `#B42318` (rojo lacre, AA ~6.3:1)
  - Estados semánticos: Éxito `#166534`, Advertencia `#92400E`, Error `#B42318`, Info `#1E40AF`.
- **Tipografía:** Títulos `Newsreader` (o `Fraunces`) + UI `Plus Jakarta Sans` + Mono `JetBrains Mono`.
- **Iconografía:** Trazos finos 1.5px monocromáticos con prioridad a jerarquía tipográfica.
- **Navegación:** Cabecera con conmutador segmentado (`Convertidor Universal` | `Suite PDF` | `Flujos` | `Motores`) + sub-barra fija de rutas I/O + índice lateral de categorías dentro de `Suite PDF` + panel lateral derecho deslizable para cola y logs.

#### Propuesta 3: «Estudio Grafito / Sala de Montaje» *(Oscuro carbón neutro profesional, sin azul ni neón)*
- **Paleta HEX (contraste AA/AAA):**
  - Fondo ventana (`bg-canvas`): `#141413`
  - Superficie panel (`bg-surface`): `#1E1E1C`
  - Superficie elevada / inputs (`bg-elevated`): `#282825`
  - Borde estructural (`border-default`): `#383834` | Borde activo (`border-strong`): `#52524C`
  - Texto principal (`text-primary`): `#F2F1EC` (AAA ~16.2:1)
  - Texto secundario (`text-secondary`): `#A8A69E` (AA/AAA ~7.5:1)
  - Acento principal (`accent-amber`): `#E09F3E` (ámbar latón mate, AAA ~7.9:1 sobre `#1E1E1C`) con texto botón `#141413` (AAA ~8.7:1)
  - Estados semánticos sobre `#1E1E1C`: Éxito `#4ADE80`, Advertencia `#FBBF24`, Error `#F87171`, Info `#93C5FD`.
- **Tipografía:** UI `Inter` (o `Geist Sans`, con `tabular-nums`) + Mono `JetBrains Mono`.
- **Iconografía:** Iconos compactos 16px/20px trazo 1.5px + indicadores LED discretos sólidos de 6px (sin glow) para *Watch Folder* y estado de motores.
- **Navegación:** Layout de 3 paneles estilo estudio (rail + selector lateral izquierdo, área de trabajo central con barra de rutas I/O, inspector y cola técnica a derecha/abajo).

---

## 3. Mapa de formatos y motores locales

### 3.1 Suite PDF completa (100 % local)
| Categoría | Funcionalidades | Motores / Librerías locales |
|---|---|---|
| **1. Organizar PDF** | Unir (reordenando), Dividir (rangos, cada N, sueltas), Eliminar/Extraer páginas, Organizador visual (miniaturas drag & drop, rotar, borrar), Escaneo/fotos a PDF (recorte, enderezado, contraste) | `qpdf`, `PDFium`/`Poppler`, `ImageMagick`, librería PDF nativa |
| **2. Optimizar PDF** | Comprimir (3 niveles: extrema, equilibrada, alta calidad), Reparar (reconstrucción XREF), OCR PDF local con selección de idioma | `Ghostscript`, `qpdf`, `Tesseract` / `OCRmyPDF` |
| **3. Convertir a PDF** | Imágenes (JPG, PNG, WEBP, TIFF, HEIC) con tamaño/orientación/márgenes; Word (DOC/DOCX/ODT), PowerPoint (PPT/PPTX/ODP), Excel (XLS/XLSX/ODS), HTML a PDF | `ImageMagick`, librería PDF nativa, `LibreOffice --headless`, `WebView2`/motor HTML local |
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

## 4. Rutas de entrada/salida, cola y gestor de motores
- **Entrada predeterminada persistente:** carpeta fija configurable; el selector abre ahí; botón de carga rápida de toda la carpeta; **Watch Folder** opcional; arrastrar y soltar archivos o carpetas completas.
- **Salida predeterminada persistente:** siempre visible y editable en la UI; 3 modos en un clic: (1) Carpeta fija (con subcarpetas opcionales por formato o fecha), (2) Misma carpeta que el original, (3) Carpeta puntual para el lote actual.
- **Anticolisión segura:** por defecto nunca sobrescribe ni borra originales (renombrado secuencial); omitir o sobrescribir solo bajo opción explícita.
- **Cola concurrente:** ejecución en segundo plano sin bloquear UI, progreso individual y global, pausa/cancelación, botón «Abrir carpeta destino» y visor desplegable de comando ejecutado + log técnico.
- **Pestaña «Motores»:** descubre binarios en (1) carpeta `bin/` portable junto al `.exe`, (2) `PATH` del sistema, y (3) rutas estándar de Windows; muestra qué categorías desbloquea cada motor y permite instalar faltantes en un clic mediante `winget`.

---

## 5. Arquitectura de carpetas propuesta
```text
Conversor Universal/
├── AGENTS.md
├── PROJECT_SPEC.md
├── HANDOFF.md
├── .gitignore
├── scripts/
│   ├── dev.ps1
│   ├── check.ps1
│   ├── build-portable.ps1
│   └── build-installer.ps1
├── src/
│   ├── ConversorUniversal.Core/
│   │   ├── Detection/          # Detección real por magic bytes / MIME
│   │   ├── Paths/              # Rutas largas Windows, anticolisión, modos I/O, Watch Folder
│   │   ├── Engines/            # Descubrimiento (bin/, PATH, estándar), winget, ProcessRunner
│   │   ├── Queue/              # Cola concurrente, progreso, cancelación, logs y comandos
│   │   ├── Converters/         # StructuredData (nativo), Video, Audio, Image, Document, Archive
│   │   ├── Pdf/                # Organize, Optimize, ToPdf, FromPdf, Edit, Security
│   │   └── Workflows/          # Motor de recetas encadenadas
│   ├── ConversorUniversal.App/ # UI nativa (Themes/tokens, Assets, Controls, ViewModels, Views)
│   └── ConversorUniversal.Tests/
└── bin/                        # (Ignorado en Git) Binarios externos portables opcionales
```
*(Si se elige Opción B — Tauri v2, se mantiene exactamente la misma división modular entre `src-tauri/src/` en Rust y `src/` en React/TypeScript).*

---

## 6. Plan incremental por fases (cada hito = checkpoint verificable en `main`)
1. **Fase 0 (`v0.1.0`) — Gobernanza y diseño:** Git (`main`/`dev`), `.gitignore`, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`, auditoría del entorno y aprobación de dirección visual + stack.
2. **Fase 1 (`v0.2.0`) — Esqueleto compilable, sistema de diseño, rutas I/O y Motores:** App base compilable a `.exe`, tokens visuales aprobados, navegación principal, barra persistente I/O, *Watch Folder*, drag & drop, anticolisión y pestaña **Motores** con detección + `winget`.
3. **Fase 2 (`v0.3.0`) — Cola concurrente, detección MIME y Convertidor Nativo + Multimedia:** Detección real por firma, cola concurrente con logs/comandos, datos estructurados nativos (JSON/YAML/TOML/XML/CSV/TSV), archivos comprimidos (`7z`), imágenes/RAW/SVG (`ImageMagick`), vídeo y audio (`FFmpeg` + remux `-c copy` + subtítulos).
4. **Fase 3 (`v0.4.0`) — Documentos/Ebooks + Suite PDF (Organizar y Optimizar):** `LibreOffice`/`Pandoc`/`Calibre`; PDF Unir, Dividir, Eliminar/Extraer, Organizador visual por miniaturas, Escaneo/fotos a PDF, Comprimir (3 niveles), Reparar y OCR local.
5. **Fase 4 (`v0.5.0`) — Suite PDF (Convertir a PDF y desde PDF):** Imágenes/Office/HTML a PDF; PDF a JPG/PNG (DPI o imágenes incrustadas), DOCX, PPTX, XLSX/tablas, PDF/A y Markdown limpio.
6. **Fase 5 (`v0.6.0`) — Suite PDF (Editar, Seguridad y Comparador):** Rotar, numeración, marca de agua, recorte, editor básico y formularios; desbloquear, proteger AES-256, firmar (visual + `.p12`/`.pfx`), censura/redacción permanente real y comparador de 2 PDFs.
7. **Fase 6 (`v1.0.0`) — Flujos de trabajo (Workflows) y entrega `.exe` final:** Constructor/ejecutor de recetas reutilizables, pruebas integrales de rutas largas/tildes/espacios en Windows, compilación `.exe` portable e instalador NSIS/MSI.
