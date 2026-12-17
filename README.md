# Recast — Convertidor Universal y Suite PDF 100 % Local para Windows

**Recast** (`Recast.exe`) es una aplicación de escritorio nativa para Windows (`.NET 10` + Avalonia UI 11) que combina un **Convertidor Universal de Archivos** con una **Suite PDF completa** y **Flujos de Trabajo encadenados**, ejecutando **el 100 % de las operaciones de usuario en tu propio equipo** sin nube, sin telemetría y sin subir tus documentos a servidores externos.

---

## Características principales

- **Convertidor Universal inteligente:** detección real por firma binaria/MIME (no solo por extensión), verificador estricto de compatibilidad (bloquea conversiones imposibles como `PNG → MP4`), cola concurrente con progreso, pausa y cancelación.
- **Suite PDF completa (100 % local):**
  - *Organizar:* Unir, Dividir (rangos, cada N páginas, sueltas), Extraer/Eliminar, Organizador visual *drag & drop*, Escaneo/Fotos a PDF.
  - *Optimizar:* Comprimir (3 niveles), Reparar XREF y OCR local multilingüe con descarga en 1 clic de modelos `.traineddata`.
  - *Convertir a PDF:* Imágenes (tamaño, orientación y márgenes), Office (`LibreOffice --headless` aislado) y HTML con **Microsoft Edge headless**.
  - *Convertir desde PDF:* PDF a JPG/PNG (renderizado 150/300/600 DPI o extracción de imágenes incrustadas), PDF a DOCX/PPTX (`--infilter`), PDF a Excel (`.xlsx`) y Markdown (`.md`) **100 % nativos**, y PDF/A-2b.
  - *Editar:* Rotar, Numerar páginas, Marca de agua (texto o imagen con opacidad real), Recortar `/CropBox` respetando `/Rotate`, Formularios `AcroForm` (rellenar y aplanar) y Editor básico.
  - *Seguridad y Comparador:* Proteger con **AES-256 real** (`QPDF` vía `@argsfile` con ACL restringida), Desbloquear, **Censura permanente real** con saneamiento de metadatos y verificación `PdfPig`, Firma visual a mano alzada + Firma digital **PKCS#7 / CMS** (`.p12`/`.pfx`), y Comparador textual/visual de 2 PDFs.
- **Flujos de trabajo encadenados (Workflows):** combina conversiones y pasos PDF en recetas `.json` reutilizables (sin guardar nunca contraseñas), con 4 plantillas integradas y asignación opcional al *Watch Folder*.
- **9 temas curados (5 oscuros + 4 claros):** cambio en vivo sin reinicio y contraste WCAG AA verificado.
- **Política no destructiva:** nunca sobrescribe ni borra tus archivos originales por defecto (renombrado secuencial seguro `archivo (1).ext`).

---

## Instalación en Windows («instalar y usar», sin permisos de administrador)

Las compilaciones oficiales de entrega son **autocontenidas (`--self-contained true` para `win-x64`)**: funcionan en cualquier Windows 10/11 recién formateado sin instalar `.NET 10 Runtime`.

1. **Instalador estándar (`Recast-Setup-<versión>.exe`):**
   - Instala por defecto a nivel de usuario en `%LocalAppData%\Programs\Recast` (sin exigir administrador).
   - Guarda configuración, flujos y logs en `%AppData%\Recast\` y los motores locales en `%LocalAppData%\Recast\bin\`.
2. **Versión 100 % Portable (`Recast-Portable-<versión>-win-x64.zip`):**
   - Descomprime en cualquier carpeta o pendrive USB y ejecuta `Recast.exe`.
   - Gracias al marcador `portable.mode`, guarda todo en subcarpetas relativas `data/` y `bin/` sin dejar rastro en `%AppData%` ni en el Registro.

### Verificar integridad (`SHA256SUMS.txt`)
Cada entrega genera un archivo `SHA256SUMS.txt`. Para verificar tu descarga en PowerShell:

```powershell
Get-FileHash .\Recast-Setup-1.0.2.exe -Algorithm SHA256
Get-FileHash .\Recast-Portable-1.0.2-win-x64.zip -Algorithm SHA256
```
Compara el hash resultante con la línea correspondiente en `SHA256SUMS.txt`.

> **Nota sobre Windows SmartScreen:** Recast es software abierto compilado sin certificado de firma de código comercial (EV). La primera vez que abras `Recast-Setup.exe` o `Recast.exe`, Windows Defender SmartScreen puede mostrar «Windows protegió su PC». Pulsa **Más información → Ejecutar de todas formas** solo después de comprobar que descargaste el archivo desde el repositorio oficial y verificaste su hash SHA-256.

---

## Formatos soportados y motores locales

| Categoría | Formatos | Motor local |
|---|---|---|
| **Datos estructurados** | JSON, YAML, TOML, XML, CSV, TSV | **Nativo** (integrado) |
| **PDF nativo** | Unir, Dividir, Rotar, Numerar, Marca de agua, Recortar, AcroForm, Editor, Firma PKCS#7, PDF→MD, PDF→XLSX, Diff textual | **Nativo** (`PDFsharp` + `PdfPig` + `SkiaSharp` + `OpenXml`) |
| **Vídeo y Audio** | MP4, MKV, WEBM, MOV, AVI, GIF, WebP, MP3, WAV, FLAC, M4A, OGG, OPUS, SRT/ASS/VTT | `FFmpeg` (descarga portable 1 clic) |
| **Imágenes y RAW** | JPG, PNG, WEBP, AVIF, HEIC, TIFF, BMP, ICO, PSD, SVG, DNG/CR2/NEF/ARW | `ImageMagick` |
| **Comprimidos** | ZIP, 7Z, TAR, GZ, BZ2, XZ, ZST, RAR (extracción) | `7-Zip` |
| **PDF avanzado** | Comprimir, PDF/A-2b, AES-256, Reparar, Miniaturas, Censura 300 DPI, OCR | `Ghostscript`, `QPDF`, `Poppler`, `Tesseract` |
| **Documentos y Ebooks** | DOCX, DOC, ODT, XLSX, PPTX, HTML, MD, RTF, LaTeX, EPUB, MOBI, AZW3 | `Microsoft Edge` (HTML), `LibreOffice`, `Pandoc`, `Calibre` |

En el primer arranque, el asistente ofrece descargar en 1 clic el **Pack Esencial**, el **Pack Completo** o **Omitir e instalar bajo demanda**.

---

## Rutas I/O, Watch Folder y Autoactualización
- **Rutas persistentes:** configura tu carpeta de Entrada y Salida fija en la barra superior (o elige *Misma carpeta que el original* / *Carpeta puntual*).
- **Watch Folder:** activa la vigilancia para detectar archivos nuevos en la carpeta de Entrada (espera automáticamente a que finalice la copia y se libere el bloqueo de escritura antes de procesarlos). Opcionalmente puedes asignarle un **Flujo de trabajo** automático.
- **Autoactualización Git (bajo demanda):** desactivada al arrancar (`CheckOnStartup = false`). Verifica `SHA256SUMS.txt`, crea backup automático, ofrece reversión en 1 clic y **nunca borra `workflows/`, tu configuración ni `bin/`**.

---

## Compilación local desde código fuente (desarrolladores)

Requisitos: `.NET 10 SDK` (y opcionalmente `Inno Setup 6` para generar `Setup.exe`).

```powershell
# Ejecutar en desarrollo
powershell -ExecutionPolicy Bypass -File scripts/dev.ps1

# Compilar en Release y ejecutar todas las pruebas xUnit
powershell -ExecutionPolicy Bypass -File scripts/check.ps1

# Generar paquete 100 % Portable autocontenido (.zip + SHA256SUMS.txt)
powershell -ExecutionPolicy Bypass -File scripts/build-portable.ps1

# Generar instalador Setup.exe autocontenido (+ SHA256SUMS.txt)
powershell -ExecutionPolicy Bypass -File scripts/build-setup.ps1
```
*(Añade `-IncludeEngines` a los scripts de empaquetado si deseas incluir binarios offline desde `packaging/engines-cache/`).*
