# HANDOFF.md — Registro Vivo de Estado y Checkpoints

**Última actualización:** 2026-12-17  
**Fase actual:** Fase 2 (`v0.3.0`) completada y publicada en GitHub — Lista para iniciar Fase 3 (`v0.4.0`)  
**Rama activa:** `dev`  
**Remoto GitHub:** `https://github.com/fabi799/Recast` (público)  
**Estado:** 44/44 pruebas xUnit aprobadas, 0 advertencias/errores, `Recast.exe` v0.3.0 compilado y verificado.

---

## 1. Qué está terminado
- **Fase 0 (`v0.1.0`):** Gobernanza Git (`main`/`dev`), `.gitignore` estricto, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`.
- **Fase 1 (`v0.2.0` + `v0.2.1`):**
  - Rebrand a **Recast** (`Recast.exe`) con icono propio (`recast.ico`/`recast-logo.png`), sistema visual **Estudio Grafito** simplificado con iconos vectoriales, barra I/O slim con Flyout de opciones, Watch Folder, Drag & Drop, anticolisión no destructiva, gestor de 11 motores locales (`winget`) y **Autoactualizador desde Git** con rollback apuntando por defecto a `https://github.com/fabi799/Recast.git`.
- **Fase 2 (`v0.3.0`) — Detección por firma, Verificador de compatibilidad, Cola concurrente y Convertidores:**
  - `Core/Detection/FormatDetector.cs`: detección real por *magic bytes* / MIME (incluyendo detección de extensiones engañosas, p. ej. PNG renombrado a `.jpg`).
  - `Core/Detection/FormatCompatibilityRegistry.cs`: **Verificador estricto de compatibilidad** que filtra en la UI los destinos legales por archivo (una imagen PNG nunca ofrece `.mp4`, `.mp3`, `.json` o `.zip`) y bloquea en el router cualquier conversión cruzada incompatible.
  - `Core/Converters/StructuredDataConverter.cs`: convertidor **100 % nativo sin binarios externos** entre `JSON`, `YAML`, `TOML`, `XML`, `CSV` y `TSV` preservando acentos/Unicode.
  - `Core/Converters/ArchiveConverter.cs`: wrapper `7-Zip` (`ZIP`, `7Z`, `TAR`, `GZ`, `BZ2`, `XZ`, `ZST` y reempaquetado desde `RAR`).
  - `Core/Converters/ImageConverter.cs`: wrapper `ImageMagick` (`JPG`, `PNG`, `WEBP`, `AVIF`, `HEIC/HEIF`, `TIFF`, `BMP`, `GIF`, `ICO`, `TGA`, `PSD`, rasterizado `SVG`, RAW `DNG/CR2/NEF/ARW` e Imagen → `PDF`).
  - `Core/Converters/VideoAudioConverter.cs`: wrapper `FFmpeg` (vídeo, audio, **remux rápido `-c copy`**, GIF/WebP animado, extracción de audio `-vn`, extracción de subtítulos `SRT`/`ASS`/`VTT` y cálculo de progreso en vivo).
  - `Core/Queue/ConversionQueueManager.cs`: cola concurrente con progreso individual/global, pausa/reanudación, cancelación, apertura del archivo convertido en Explorador, visor de comando/log por trabajo y bloqueo real del autoactualizador Git mientras hay trabajos activos.
  - Verificación: `scripts/check.ps1` (**0 errores, 0 advertencias, 44/44 pruebas xUnit correctas**) y `dist/portable/Recast.exe` smoke-tested.

---

## 2. Qué queda pendiente
- **Fase 3 (`v0.4.0`) — Documentos/Ebooks + Suite PDF (Organizar y Optimizar):**
  - Convertidor de Documentos/Ebooks (`LibreOffice --headless`, `Pandoc`, `Calibre` opcional).
  - Suite PDF Organizar: Unir, Dividir, Eliminar/Extraer páginas, **Organizador visual con cuadrícula de miniaturas drag & drop**, y Escaneo/fotos a PDF.
  - Suite PDF Optimizar: Comprimir (3 niveles), Reparar XREF y **OCR PDF local** por idioma (`Tesseract`).
- **Fases 4–6 (`v0.5.0` → `v1.0.0`):** PDF Convertir a/desde, PDF Editar/Seguridad/Censura permanente/Comparador y Flujos de trabajo (Workflows) encadenados.

---

## 3. Decisiones técnicas tomadas
- **Verificador de compatibilidad en doble capa:** (1) UI filtrada por archivo + selector de lote que solo afecta a archivos compatibles, y (2) validación dura en `UniversalConversionRouter` antes de resolver rutas o lanzar procesos.
- **Árbol canónico normalizado en `StructuredDataConverter`:** normaliza `JsonElement`, `YamlDotNet`, `TomlTable`/`TomlTableArray`, `XDocument` y `CsvHelper` sobre una representación única `Dictionary<string, object?>` / `List<object?>`, evitando dependencias externas para datos estructurados.
- **Identidad GitHub y remoto:** configurado a nivel local `user.name = fabi799` y `user.email = 44668338+fabi799@users.noreply.github.com`, con remoto público `origin` en `https://github.com/fabi799/Recast.git`.

---

## 4. Tabla de Puntos de retorno (Checkpoints)

| Tag / Checkpoint | Rama | Qué funciona y está verificado en este punto | Cómo volver atrás de forma segura |
|---|---|---|---|
| `v0.1.0` | `main` | Gobernanza inicial completa (`.gitignore`, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`), repositorio limpio sin código de app. | `git checkout v0.1.0` / `git switch -c recuperacion-v0.1.0 v0.1.0` |
| `v0.2.0` | `main` | Fase 1 base: app Avalonia 11 (.NET 10) Estudio Grafito, rutas I/O, Watch Folder, Motores (`winget`), Autoactualizador Git, 24/24 tests. | `git checkout v0.2.0` / `git switch -c recuperacion-v0.2.0 v0.2.0` |
| `v0.2.1` | `main` | Rebrand a **Recast** (`Recast.exe`), icono propio (`recast.ico`/`recast-logo.png`), interfaz simplificada con iconos vectoriales y repositorio público `fabi799/Recast`. | `git checkout v0.2.1` / `git switch -c recuperacion-v0.2.1 v0.2.1` |
| `v0.3.0` | `main` | **Fase 2 completa:** detección real por firma/MIME, **Verificador estricto de compatibilidad**, cola concurrente (progreso/pausa/cancelar/logs), convertidor nativo `JSON/YAML/TOML/XML/CSV/TSV`, wrappers `7z`, `ImageMagick` y `FFmpeg` (`-c copy`, audio, subtítulos), 44/44 tests xUnit y `Recast.exe` verificado. | `git checkout v0.3.0`<br>`git switch -c recuperacion-v0.3.0 v0.3.0`<br>`git checkout dev; git reset --hard v0.3.0` |
