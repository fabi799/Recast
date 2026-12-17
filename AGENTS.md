# AGENTS.md — Guía Operativa para Agentes

Este archivo define las reglas operativas, arquitectura, convenciones y restricciones obligatorias para cualquier agente o desarrollador que trabaje en **Conversor Universal**.

---

## 1. Propósito y principios no negociables
- **Producto:** **Recast** (`Recast.exe`) — aplicación de escritorio nativa para Windows compilable a `Setup.exe` y `.zip` portable 100 % autocontenido, que combina un **Convertidor Universal de Archivos** con una **Suite PDF completa al nivel de iLovePDF**, gestión persistente de rutas I/O, *Watch Folder* y **autoactualización integrada desde Git**.
- **Máxima portabilidad y cero requisitos previos («instalar y usar»):**
  - Las compilaciones de entrega en `.NET 10` se publican siempre como **autocontenidas (`--self-contained true` para `win-x64`)** para funcionar en cualquier Windows 10/11 recién formateado sin instalar el Runtime de .NET 10.
  - Nunca hardcodear rutas absolutas del PC de desarrollo; todas las rutas de datos/motores pasan por `AppRuntimeEnvironment`.
  - **Separación estricta Instalado vs. Portable:**
    - *Modo Instalado* (sin `portable.mode`): configuración, workflows y logs en `%AppData%\Recast\`; motores descargados en `%LocalAppData%\Recast\bin\`; nunca escribir datos dentro de la carpeta del `.exe`.
    - *Modo Portable* (`portable.mode` junto a `Recast.exe`): todo en subcarpetas relativas `data/` y `bin/` junto al ejecutable, sin dejar rastro en `%AppData%` ni en el Registro.
- **Motores locales listos para usar:** priorizar descarga portable directa a `bin/` sin permisos de administrador ni dependencia exclusiva de `winget` (dejando `winget` como respaldo para suites pesadas como LibreOffice), con asistente de primer arranque (*Pack Esencial*, *Pack Completo*, *Omitir bajo demanda*).
- **100 % Local en operaciones de usuario:** Cero nube, cero telemetría, cero APIs externas, cero envío de archivos a servidores. Toda conversión y operación PDF se ejecuta exclusivamente en la máquina local.
- **Autoactualización desde Git (opt-in, segura y consciente del modo):** La actualización desde Git es estrictamente bajo demanda del usuario (`CheckOnStartup = false` por defecto). Detecta modo Instalado vs. Portable para aplicar `Setup.exe /VERYSILENT` o reemplazo atómico sin borrar nunca configuraciones, workflows ni `bin/`. Bloquea la actualización si hay trabajos activos en cola, genera backup automático y ofrece reversión (*rollback*) en un clic.
- **Seguridad y política no destructiva:** Nunca sobrescribir ni borrar los archivos originales del usuario por defecto. La política anticolisión por defecto es renombrar con sufijo secuencial (`archivo (1).ext`); omitir o sobrescribir solo si el usuario lo activa explícitamente (y nunca sobrescribir el mismo archivo de entrada).
- **Rutas de Windows:** Soportar de forma segura rutas largas (`\\?\`), UNC (`\\?\UNC\...`), espacios, tildes y caracteres Unicode en todos los módulos y llamadas a subprocesos.

---

## 2. Stack técnico aprobado
> **Estado actual:** `APROBADO POR EL USUARIO` — **Opción A: C# / .NET 10 + Avalonia UI 11**.

- **Runtime / SDK:** `.NET 10` (`net10.0`, SDK `10.0.404`+)
- **Interfaz nativa:** **Avalonia UI `11.3.24`** (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`), renderizado GPU Skia, bindings compilados activados.
- **MVVM:** `CommunityToolkit.Mvvm` `8.4.2`
- **Pruebas automatizadas:** `xUnit` (`Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio`)
- **Empaquetado Windows:** `dotnet publish -r win-x64 -p:PublishSingleFile=true` (`.exe` portable) + script de instalador Windows (`Inno Setup` / NSIS).

---

## 3. Gobernanza Git y ahorro estricto de cuota
1. **Estrategia de ramas:**
   - `main`: **únicamente** código estable, verificado y compilable. Cada hito cerrado se integra en `main` con un tag semántico anotado (`v0.1.0`, `v0.2.0`, etc.).
   - `dev`: rama de desarrollo activo por fases. **Nunca trabajes directamente sobre `main`.**
2. **Ahorro de cuota Git/GitHub:**
   - **Cero micro-pushes:** trabajar con commits locales limpios y lógicos en `dev`. Agrupar `git push` únicamente al cerrar un hito verificado o cuando el usuario lo pida explícitamente.
   - **Integración limpia:** pasar de `dev` a `main` mediante merge limpio (`--no-ff` o *squash merge*), etiquetar con tag anotado y registrar el punto de retorno en `HANDOFF.md`.
   - **Cero Git LFS:** prohibido configurar o usar Git LFS.
   - **Cero CI/CD automático:** no crear workflows de GitHub Actions que se disparen en `push` o `pull_request`. Si en el futuro se añade un workflow de compilación, deberá ser estrictamente manual (`on: workflow_dispatch`).
3. **`.gitignore` estricto:**
   - Prohibido subir dependencias (`node_modules/`, `target/`, `.venv/`), compilados (`bin/`, `obj/`, `dist/`, `build/`, `.exe`, `.msi`, `.dll`), motores externos (`ffmpeg`, `qpdf`, `LibreOffice`, modelos OCR `.traineddata`), cachés ni archivos multimedia de prueba.

---

## 4. Reglas de diseño y experiencia de usuario (Anti-IA genérico)
> **Dirección visual aprobada:** **Propuesta 3 — «Estudio Grafito / Sala de Montaje»**.

- **Prohibido el aspecto genérico de IA:** nada de fondos azul oscuro con degradados morado/cian neón, nada de resplandores (*glow*), ni tarjetas flotantes sin jerarquía. Tampoco permitir fugas del azul por defecto de Windows/Fluent en focos o controles.
- **Design tokens obligatorios (`src/ConversorUniversal.App/Themes/EstudioGrafito.axaml`):**
  - Canvas `#141413` | Superficie `#1E1E1C` | Elevado `#282825`
  - Bordes: Default `#383834` | Activo/Fuerte `#52524C`
  - Texto: Principal `#F2F1EC` (AAA) | Secundario `#A8A69E` (AA/AAA)
  - Acento único: Ámbar latón `#E09F3E` (texto sobre botón `#141413`)
  - Semánticos: Éxito `#4ADE80` | Aviso `#FBBF24` | Error `#F87171` | Info `#93C5FD`
  - Tipografía: UI `Inter` (`tabular-nums`) + Mono `JetBrains Mono, Cascadia Mono, Consolas, monospace`.
  - Indicadores de estado: puntos LED sólidos de `6px` sin *glow*.

---

## 5. Convenciones de arquitectura y código
- **Separación estricta de capas:**
  - `src/ConversorUniversal.Core`: lógica de negocio pura sin dependencias de UI (`Settings`, `Paths`, `Engines`, `Updates`, y en fases siguientes `Detection`, `Queue`, `Converters`, `Pdf`, `Workflows`). Totalmente testeable con `xUnit`.
  - `src/ConversorUniversal.App`: interfaz Avalonia (`Themes`, `ViewModels`, `Views`, `Controls`). Sin lógica pesada en code-behind más allá de diálogos nativos (`StorageProvider`) y Drag & Drop.
  - `src/ConversorUniversal.Tests`: pruebas unitarias e integración sobre `Core` (generar fixtures sintéticos ligeros en `Path.GetTempPath()` y limpiarlos en `Dispose`).
- **Ejecución segura de subprocesos:** usar siempre `ProcessRunner` con `ProcessStartInfo.ArgumentList`, nunca concatenando strings en una shell.
- **Trazabilidad:** registrar el comando exacto ejecutado y su salida técnica (`stdout`/`stderr`) para el visor desplegable en la UI.

---

## 6. Comandos de build, verificación y empaquetado
- **Desarrollo:** `powershell -ExecutionPolicy Bypass -File scripts/dev.ps1` (o `dotnet run --project src/ConversorUniversal.App/ConversorUniversal.App.csproj`)
- **Compilación + Tests:** `powershell -ExecutionPolicy Bypass -File scripts/check.ps1` (ejecuta `dotnet build -c Release` + `dotnet test -c Release`)
- **Compilar versión 100 % Portable (autocontenida + `.zip`):** `powershell -ExecutionPolicy Bypass -File scripts/build-portable.ps1` (añadir `-IncludeEngines` para incluir binarios desde `packaging/engines-cache/` o `-FrameworkDependent` para pruebas locales rápidas)
- **Compilar `Setup.exe` Windows (autocontenido, sin admin por defecto):** `powershell -ExecutionPolicy Bypass -File scripts/build-setup.ps1` (añadir `-IncludeEngines` para generar un `Setup.exe` 100 % offline)

---

## 7. Archivos protegidos y mantenimiento obligatorio
- **Archivos de control en raíz (no eliminar ni desincronizar):**
  - `AGENTS.md`: actualizar si cambian stack, convenciones o comandos.
  - `PROJECT_SPEC.md`: actualizar cuando cambie el alcance técnico o se añadan módulos.
  - `HANDOFF.md`: actualizar **siempre** al cerrar cada fase o sesión, registrando lo terminado, lo pendiente, decisiones tomadas y la tabla de **Puntos de retorno (Checkpoints)**.
  - `.gitignore`: mantener estricto; nunca relajar reglas para subir binarios o dependencias.
