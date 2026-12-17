# HANDOFF.md — Registro Vivo de Estado y Checkpoints

**Última actualización:** 2026-12-17  
**Fase actual:** Fase 2 + Portabilidad total + 9 Temas (`v0.3.2`) completada y publicada en GitHub — Lista para iniciar Fase 3 (`v0.4.0`)  
**Rama activa:** `dev`  
**Remoto GitHub:** `https://github.com/fabi799/Recast` (público)  
**Estado:** 52/52 pruebas xUnit aprobadas (incluyendo verificación matemática de contraste WCAG AA >= 4.5:1 en los 9 temas), 0 advertencias/errores, `Recast.exe` verificado.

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
- **Sistema Multi-Tema en vivo (`v0.3.2`):**
  - `Core/Themes/ThemeCatalog.cs` + `App/Themes/ThemeManager.cs`: **9 temas curados sin estética genérica de IA** (5 oscuros + 4 claros): *Estudio Grafito*, *Taller Braun*, *Flexoki Papel*, *Flexoki Tinta*, *Gruvbox Tierra*, *Everforest Bosque*, *Nord Ártico*, *Prensa Editorial* y *Rosé Pine Alba*.
  - Cambio instantáneo sin reiniciar (`DynamicResource` + `RequestedThemeVariant`), persistencia en `AppSettings.ThemeId`, selector visual en 1 clic desde el pie del rail izquierdo y verificación automática de contraste WCAG AA >= 4.5:1 en `ThemeCatalogTests`.

---

## 2. Qué queda pendiente
- **Fase 3 (`v0.4.0`) — Documentos/Ebooks + Suite PDF (Organizar y Optimizar):**
  - Convertidor de Documentos/Ebooks (`LibreOffice --headless`, `Pandoc`, `Calibre` opcional).
  - Suite PDF Organizar: Unir, Dividir, Eliminar/Extraer páginas, **Organizador visual con cuadrícula de miniaturas drag & drop**, y Escaneo/fotos a PDF.
  - Suite PDF Optimizar: Comprimir (3 niveles), Reparar XREF y **OCR PDF local** por idioma (`Tesseract`).
- **Fases 4–6 (`v0.5.0` → `v1.0.0`):** PDF Convertir a/desde, PDF Editar/Seguridad/Censura permanente/Comparador y Flujos de trabajo (Workflows) encadenados.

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
| `v0.3.2` | `main` | **9 Temas curados en vivo (5 oscuros + 4 claros):** *Estudio Grafito*, *Taller Braun*, *Flexoki Papel*, *Flexoki Tinta*, *Gruvbox Tierra*, *Everforest Bosque*, *Nord Ártico*, *Prensa Editorial* y *Rosé Pine Alba*, cambio instantáneo sin reinicio, persistencia y 52/52 tests xUnit (WCAG AA verificado). | `git checkout v0.3.2`<br>`git switch -c recuperacion-v0.3.2 v0.3.2`<br>`git checkout dev; git reset --hard v0.3.2` |
