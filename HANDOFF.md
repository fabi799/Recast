# HANDOFF.md — Registro Vivo de Estado y Checkpoints

**Última actualización:** 2026-12-17  
**Fase actual:** Fase 0 — Gobernanza inicial, auditoría del entorno y propuestas de diseño/stack  
**Rama activa:** `dev`  
**Estado:** En pausa voluntaria esperando aprobación del usuario (dirección visual + stack técnico).

---

## 1. Qué está terminado
- Repositorio Git inicializado en `e:\Projectos\Conversor Universal` con rama principal `main` y rama de trabajo `dev`.
- Creado `.gitignore` estricto desde el primer commit (sin dependencias, sin compilados, sin motores externos, sin archivos multimedia de prueba, cero Git LFS).
- Creados los archivos de gobernanza y especificación en raíz:
  - `AGENTS.md` (reglas operativas, gobernanza Git/cuota, convenciones y principios).
  - `PROJECT_SPEC.md` (especificación viva, mapa de formatos/motores, 3 propuestas visuales con HEX AA/AAA, arquitectura de carpetas y plan por fases).
  - `HANDOFF.md` (este documento, con tabla de puntos de retorno).
- Auditoría real del entorno Windows completada:
  - Instalado: `Git 2.56.1`, `.NET SDK 10.0.404` (`Microsoft.WindowsDesktop.App 10.0.15`), `Edge WebView2 Runtime`, `winget v1.30.320`.
  - No instalado: `Node.js`, `Rust`/`Cargo`, `Visual Studio C++ Build Tools` (MSVC) ni motores externos de conversión.
- Checkpoint inicial etiquetado como `v0.1.0` en `main` y rama `dev` creada desde ese punto.

---

## 2. Qué queda pendiente
1. **Aprobación del usuario (bloqueante antes de escribir código):**
   - Elegir dirección visual (Propuesta 1 «Taller Braun», Propuesta 2 «Prensa Editorial» o Propuesta 3 «Estudio Grafito», más posibles ajustes).
   - Confirmar stack técnico: **Opción A (C# / .NET 10 + Avalonia UI 11)** o **Opción B (Tauri v2 tras instalar Node.js + Rust + VS C++ Build Tools)**.
2. **Fase 1 (`v0.2.0`):** Actualizar `AGENTS.md` y `PROJECT_SPEC.md` con las decisiones aprobadas, inicializar el proyecto compilable en `dev`, implementar tokens de diseño, navegación, barra persistente de rutas I/O, *Watch Folder*, política anticolisión y pestaña «Motores» con detección + `winget`.

---

## 3. Decisiones técnicas tomadas en Fase 0
- **Rama por defecto:** Aunque la configuración global de Git del equipo tenía `init.defaultbranch=master`, el repo se inicializó explícitamente con `git init -b main`.
- **Identidad Git local temporal:** Como `user.name` y `user.email` no estaban configurados globalmente en Git, se configuró una identidad temporal **solo a nivel local de este repositorio** (`Conversor Universal Dev` / `dev@local.invalid`) para poder registrar el commit inicial. El usuario deberá actualizarla con su nombre y correo real antes de hacer `git push` a un remoto:
  ```powershell
  git config user.name "Tu Nombre"
  git config user.email "tu@email.com"
  ```
- **Alternativa de stack documentada:** Siguiendo la Sección 3 del encargo, al detectar la ausencia de Rust, Node.js y MSVC Build Tools en el equipo (y la presencia de `.NET 10 SDK` listo para compilar `.exe`), se presenta **C# / .NET 10 + Avalonia UI 11** como Opción A recomendada, manteniendo **Tauri v2** como Opción B si el usuario prefiere instalar sus prerrequisitos.

---

## 4. Tabla de Puntos de retorno (Checkpoints)

| Tag / Checkpoint | Rama | Qué funciona y está verificado en este punto | Cómo volver atrás de forma segura |
|---|---|---|---|
| `v0.1.0` | `main` | Gobernanza inicial completa (`.gitignore`, `AGENTS.md`, `PROJECT_SPEC.md`, `HANDOFF.md`), repositorio limpio sin código de app y reglas de ahorro de cuota Git activas. | Inspeccionar: `git checkout v0.1.0`<br>Crear rama limpia desde el punto: `git switch -c recuperacion-v0.1.0 v0.1.0`<br>Restaurar `dev` a este punto: `git checkout dev; git reset --hard v0.1.0` |
