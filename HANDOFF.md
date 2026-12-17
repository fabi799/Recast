# HANDOFF.md — Registro Vivo de Estado y Checkpoints

**Última actualización:** 2026-12-17  
**Fase actual:** Fase 1 (`v0.2.1` publicado en GitHub) — Esperando comprobación visual del usuario antes de iniciar Fase 2 (`v0.3.0`)  
**Rama activa:** `dev`  
**Remoto GitHub:** `https://github.com/fabi799/Recast` (público)  
**Estado:** Renombrado a **Recast** (`Recast.exe`), icono propio integrado (`recast.ico` / `recast-logo.png`), interfaz simplificada con iconos vectoriales, autoactualizador apuntando por defecto a `fabi799/Recast`, 24/24 pruebas xUnit aprobadas y smoke test de `Recast.exe` verificado.

---

## 1. Qué está terminado
- **Fase 0 (`v0.1.0`):**
  - Repositorio Git (`main` + `dev`), `.gitignore` estricto (cero binarios/dependencias/LFS), `AGENTS.md`, `PROJECT_SPEC.md` y `HANDOFF.md`.
- **Fase 1 (`v0.2.0`) — Decisiones aprobadas + Esqueleto compilable:**
  - Aprobados por el usuario: **Dirección visual Propuesta 3 («Estudio Grafito / Sala de Montaje»)** y **Stack Opción A (C# / .NET 10 + Avalonia UI 11.3.24)**.
  - Añadida e implementada la nueva funcionalidad solicitada: **Autoactualización integrada desde Git** (`ConversorUniversal.Core/Updates` + pestaña «Actualizaciones Git»).
  - Solución `.NET 10` (`ConversorUniversal.sln`) con separación estricta `Core` / `App` / `Tests`:
    - `Settings`: configuración persistente JSON (`%LOCALAPPDATA%\ConversorUniversal\settings.json` o modo portable con `portable.flag`).
    - `Paths`: soporte de rutas largas Windows (`\\?\`, `\\?\UNC\...`), sanitización Unicode, resolvedor de salida con los 3 modos (`Fija` + subcarpetas formato/fecha, `Misma que el original`, `Puntual del lote`), política anticolisión no destructiva (`Renombrar (1)` por defecto, nunca sobrescribe el original de entrada) y `WatchFolderService` con debounce.
    - `Engines`: `ProcessRunner` seguro con `ArgumentList`, catálogo de 11 motores locales, `EngineDiscoveryService` (`bin/` portable → `PATH` → rutas Windows) e instalación en 1 clic vía `winget`.
    - `Updates`: `SemanticVersionComparer` y `GitSelfUpdateService` (modos `GitLocalBuild` y `GitHubRelease`, comprobación bajo demanda con `CheckOnStartup = false` por defecto, bloqueo si hay trabajos en cola o working tree sucio, staging + backup previo + script de swap atómico y reversión a backups locales).
    - `App`: interfaz Avalonia `11.3.24` fiel al sistema **Estudio Grafito** (`#141413` / `#1E1E1C` / `#282825`, acento ámbar latón `#E09F3E`, texto `#F2F1EC`, LEDs sólidos `6px` sin glow, cero azul/neón), barra superior persistente I/O, Drag & Drop nativo de archivos/carpetas, 5 vistas (`Convertidor`, `Suite PDF`, `Flujos`, `Motores`, `Actualizaciones`) y cajón inferior plegable de registro técnico.
  - Scripts PowerShell en `scripts/`: `dev.ps1`, `check.ps1`, `build-portable.ps1`, `build-installer.ps1`.
  - Verificación completa: `scripts/check.ps1` (0 errores, 0 advertencias, **24/24 pruebas xUnit correctas**), `scripts/build-portable.ps1` (`dist/portable/ConversorUniversal.exe`, 25.63 MB) y smoke test de arranque correcto.

---

## 2. Qué queda pendiente
- **Fase 2 (`v0.3.0`) — Cola concurrente, detección real por magic bytes/MIME y Convertidor Nativo + Multimedia:**
  - Módulo `Detection` (magic bytes/MIME sin depender solo de la extensión).
  - Módulo `Queue` (cola concurrente con progreso individual/global, pausa/cancelación, abrir destino y visor de comando + log por trabajo).
  - Convertidor nativo 100 % sin binarios externos para **Datos estructurados** (`JSON`, `YAML`, `TOML`, `XML`, `CSV`/`TSV`).
  - Wrappers de **Archivos comprimidos** (`7z`), **Imágenes/RAW/SVG** (`ImageMagick`), **Vídeo y Audio** (`FFmpeg` con remux `-c copy`, extracción de audio y subtítulos).
- **Fases 3–6 (`v0.4.0` → `v1.0.0`):** Documentos/Ebooks, Suite PDF completa (Organizar, Optimizar/OCR, A/Desde PDF, Editar, Seguridad/Censura real/Comparar) y Flujos de trabajo encadenados.

---

## 3. Decisiones técnicas tomadas
- **Avalonia `11.3.24` + `Avalonia.Fonts.Inter` + `CommunityToolkit.Mvvm 8.4.2`:** versión estable y homogénea en `.NET 10`, con `AvaloniaUseCompiledBindingsByDefault=true` y `<longPathAware>true</longPathAware>` en `app.manifest`.
- **Anulación completa del acento Fluent:** se sobreescribieron `SystemAccentColor` y recursos relacionados en `EstudioGrafito.axaml` con `#E09F3E` para garantizar cero fugas azules.
- **Autoactualización Git opt-in y atómica:** desactivada al arranque por defecto para preservar el comportamiento offline y ahorrar cuota Git; el reemplazo de binarios se realiza mediante script auxiliar `update-swap.ps1` tras respaldar la versión actual en `%LOCALAPPDATA%\ConversorUniversal\backups\`.
- **Identidad GitHub y remoto:** configurado a nivel local del repositorio `user.name = fabi799` y `user.email = 44668338+fabi799@users.noreply.github.com`, con remoto público `origin` en `https://github.com/fabi799/Recast.git`.

---

## 4. Tabla de Puntos de retorno (Checkpoints)

| Tag / Checkpoint | Rama | Qué funciona y está verificado en este punto | Cómo volver atrás de forma segura |
|---|---|---|---|
| `v0.1.0` | `main` | Gobernanza inicial completa (`.gitignore`, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`), repositorio limpio sin código de app. | Inspeccionar: `git checkout v0.1.0`<br>Nueva rama: `git switch -c recuperacion-v0.1.0 v0.1.0` |
| `v0.2.0` | `main` | Fase 1 completa: app Avalonia 11 (.NET 10) con tema **Estudio Grafito**, barra persistente I/O, Watch Folder, Drag & Drop, anticolisión segura, gestor de 11 Motores (`winget`), **Autoactualizador desde Git** con rollback, 24/24 tests xUnit y `.exe` portable compilable y probado. | Inspeccionar: `git checkout v0.2.0`<br>Nueva rama: `git switch -c recuperacion-v0.2.0 v0.2.0`<br>Restaurar `dev`: `git checkout dev; git reset --hard v0.2.0` |
| `v0.2.1` | `main` | Rebrand a **Recast** (`Recast.exe`), icono propio (`recast.ico`/`recast-logo.png`), interfaz simplificada con iconos vectoriales, repositorio público `https://github.com/fabi799/Recast` enlazado y configurado por defecto en el autoactualizador. | Inspeccionar: `git checkout v0.2.1`<br>Nueva rama: `git switch -c recuperacion-v0.2.1 v0.2.1`<br>Restaurar `dev`: `git checkout dev; git reset --hard v0.2.1` |
