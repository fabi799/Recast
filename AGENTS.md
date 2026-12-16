# AGENTS.md — Guía Operativa para Agentes

Este archivo define las reglas operativas, arquitectura, convenciones y restricciones obligatorias para cualquier agente o desarrollador que trabaje en **Conversor Universal**.

---

## 1. Propósito y principios no negociables
- **Producto:** Aplicación de escritorio nativa para Windows compilable a `.exe` (portable y/o instalador NSIS/MSI) que combina un **Convertidor Universal de Archivos** con una **Suite PDF completa al nivel de iLovePDF**, más gestión persistente de rutas de entrada/salida y *Watch Folder*.
- **100 % Local:** Cero nube, cero telemetría, cero APIs externas, cero envío de archivos a servidores. Toda conversión y operación PDF se ejecuta en la máquina local.
- **Seguridad y política no destructiva:** Nunca sobrescribir ni borrar los archivos originales del usuario por defecto. La política anticolisión por defecto es renombrar con sufijo secuencial (`archivo (1).ext`); omitir o sobrescribir solo si el usuario lo activa explícitamente.
- **Rutas de Windows:** Soportar de forma segura rutas largas (`\\?\`), espacios, tildes y caracteres Unicode en todos los módulos y llamadas a subprocesos.

---

## 2. Estado del stack técnico y auditoría del entorno
> **Estado actual:** `PENDIENTE DE APROBACIÓN DEL USUARIO` (Fase 0).

Auditoría real del equipo Windows en Fase 0:
- **Disponible y listo para compilar `.exe` hoy:**
  - `.NET SDK 10.0.404` (`Microsoft.WindowsDesktop.App 10.0.15`)
  - `Microsoft Edge WebView2 Runtime`
  - `winget v1.30.320`
  - `Git 2.56.1`
- **No instalado actualmente (requisito de Tauri v2):**
  - `Node.js` (`node`/`npm`/`pnpm`)
  - `Rust` (`rustc`/`cargo`)
  - `Visual Studio C++ Build Tools` (`cl.exe` / MSVC, ~5–6 GB)
  - Motores externos (`ffmpeg`, `magick`, `qpdf`, `gswin64c`, `soffice`, `pandoc`, `tesseract`, `7z`, `pdftoppm`, `ebook-convert`).

Opciones propuestas al usuario:
- **Opción A (Recomendada para este entorno):** **C# / .NET 10 + Avalonia UI 11** (MVVM con `CommunityToolkit.Mvvm`, GPU Skia, `.exe` nativo portable/instalador).
- **Opción B (Stack original):** **Tauri v2 (Rust + React/TypeScript + CSS moderno)**, tras instalar Node.js, Rustup y VS C++ Build Tools vía `winget`.

*Una vez aprobado el stack, esta sección y la sección de comandos se actualizarán con las herramientas exactas.*

---

## 3. Gobernanza Git y ahorro estricto de cuota
1. **Estrategia de ramas:**
   - `main`: **únicamente** código estable, verificado y compilable. Cada hito cerrado se integra en `main` con un tag semántico anotado (`v0.1.0`, `v0.2.0`, etc.).
   - `dev`: rama de desarrollo activo por fases. **Nunca trabajes directamente sobre `main`.**
2. **Ahorro de cuota Git/GitHub:**
   - **Cero micro-pushes:** trabajar con commits locales limpios y lógicos en `dev`. Agrupar `git push` únicamente al cerrar un hito verificado o cuando el usuario lo pida explícitamente.
   - **Integración limpia:** pasar de `dev` a `main` mediante *squash merge* o merge limpio, etiquetar con tag anotado y registrar el punto de retorno en `HANDOFF.md`.
   - **Cero Git LFS:** prohibido configurar o usar Git LFS.
   - **Cero CI/CD automático:** no crear workflows de GitHub Actions que se disparen en `push` o `pull_request`. Si en el futuro se añade un workflow de compilación, deberá ser estrictamente manual (`on: workflow_dispatch`).
3. **`.gitignore` estricto:**
   - Prohibido subir dependencias (`node_modules/`, `target/`, `.venv/`), compilados (`bin/`, `obj/`, `dist/`, `build/`, `.exe`, `.msi`, `.dll`), motores externos (`ffmpeg`, `qpdf`, `LibreOffice`, modelos OCR `.traineddata`), cachés ni archivos multimedia de prueba.

---

## 4. Reglas de diseño y experiencia de usuario (Anti-IA genérico)
- **Prohibido el aspecto genérico de IA:** nada de fondos azul oscuro con degradados morado/cian neón, nada de resplandores (*glow*), ni tarjetas flotantes sin jerarquía ni estética genérica de plantilla web.
- **Design tokens obligatorios:** toda la UI debe construirse usando exclusivamente la paleta HEX, contraste AA/AAA, par tipográfico, iconografía y estructura de navegación aprobados en `PROJECT_SPEC.md`.
- **No empezar código de UI** hasta que el usuario haya aprobado explícitamente la dirección visual y el stack.

---

## 5. Convenciones de arquitectura y código
- **Separación estricta de capas:**
  - `Core`: lógica de negocio pura sin dependencias de UI (detección MIME por magic bytes, gestión de rutas, descubrimiento y ejecución de motores, cola concurrente, convertidores, suite PDF y motor de workflows). Totalmente testeable de forma automatizada.
  - `App`: capa de interfaz, *design tokens*, controles reutilizables y enlace de estado (ViewModels / Stores).
  - `Tests`: pruebas unitarias y de integración sobre `Core` (sin depender de archivos binarios pesados en Git; generar fixtures sintéticos ligeros en tiempo de test).
- **Ejecución segura de subprocesos:** pasar siempre argumentos como listas tipadas (`ArgumentList` / `Command::args`), nunca concatenando strings en una shell para evitar fallos con espacios, tildes o inyección de comandos.
- **Trazabilidad:** cada trabajo en cola debe registrar el comando exacto ejecutado y su salida técnica (`stdout`/`stderr`) para el visor desplegable en la UI.

---

## 6. Comandos de build, verificación y empaquetado
*(Pendiente de poblar con los comandos exactos al aprobar el stack en Fase 1. Se estandarizarán mediante scripts en `scripts/`)*:
- `scripts/dev.ps1` — Ejecución en modo desarrollo.
- `scripts/check.ps1` — Compilación + pruebas + verificación estática.
- `scripts/build-portable.ps1` — Generación de `.exe` portable en `dist/portable/`.
- `scripts/build-installer.ps1` — Generación de instalador Windows (NSIS/MSI).

---

## 7. Archivos protegidos y mantenimiento obligatorio
- **Archivos de control en raíz (no eliminar ni desincronizar):**
  - `AGENTS.md`: actualizar si cambian stack, convenciones o comandos.
  - `PROJECT_SPEC.md`: actualizar cuando se apruebe el diseño/stack o cambie el alcance técnico.
  - `HANDOFF.md`: actualizar **siempre** al cerrar cada fase o sesión, registrando lo terminado, lo pendiente, decisiones tomadas y la tabla de **Puntos de retorno (Checkpoints)**.
  - `.gitignore`: mantener estricto; nunca relajar reglas para subir binarios o dependencias.
