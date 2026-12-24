# ITACHI Integration Catalog

This document is the integration plan for the ITACHI Complete Suite. It is not a claim that these dependencies or features are already installed.

## Architecture constraints

- Keep the existing ITACHI C#/.NET 10 service, cockpit, settings application, named-pipe IPC, Guardian permissions, and current visual design.
- Integrate external projects as isolated adapters or local sidecar services. Do not replace the ITACHI UI with another project's UI.
- Pin dependencies to reviewed releases/commits; record license, notices, model-weight licenses, transitive dependencies, and security posture before bundling.
- Secrets belong in Windows Credential Manager/DPAPI-backed storage, never source code, logs, screenshots, or plain-text settings exports.
- All computer-control tools must be allow-listed, scoped, auditable, interruptible, and approval-gated for consequential actions.
- Skill Forge must validate manifests, permissions, hashes/signatures, run tests in a restricted sandbox, and require owner approval before activation. Generated code must never execute automatically with unrestricted access.
- Windows shutdown/restart is a distinct, explicit, confirmation-gated OS action. “Exit ITACHI” must only stop ITACHI and its child processes; it must not shut down Windows.
- YouTube and other sites should open in a separate visible WebView2 window, not a hidden background browser.

## Feature branches

Each branch is an isolated workstream. Branch existence does not mean its feature is implemented or merged.

| Branch | Scope |
|---|---|
| feature/ai-provider-hub | Provider profiles, multiple keys, model enumeration, OpenAI-compatible endpoints, Ollama |
| feature/voice-elevenlabs-offline | ElevenLabs voice profiles, Whisper, Silero VAD, Kokoro/Windows fallback |
| feature/sharingan-vision | Screen/window context, OCR, webcam/document vision, privacy indicator |
| feature/windows-automation-lifecycle | UI Automation, app/file launch, process/window controls, mini-browser, clean exit |
| feature/skill-forge-autoheal | Skill lifecycle, sandboxing, validation, test runner, rollback, diagnostic repair proposals |
| feature/research-knowledge-hub | Research with sources, retrieval, visual explainers |
| feature/media-mythology-studio | Video workflow, subtitles, silence detection, original mythology video production |
| feature/office-document-studio | DOCX, XLSX, PPTX and PDF generation/conversion |
| feature/hologlobe-maps | Globe, map, routes and public flight/POI data adapters |
| feature/spotify-smart-home | Spotify controls and Home Assistant/Tuya adapters |
| feature/android-companion-sync | Android companion, encrypted task/note/summary sync |
| feature/security-permissions-audit | Credential protection, approval policies, audit chain, emergency stop |

## Candidate open-source components to evaluate

These are candidates, not approved bundled dependencies. Verify each repository's current license, release health, dependency tree, model/asset terms, and security before integrating.

| Component | Intended use | Repository |
|---|---|---|
| FlaUI | Native Windows UI Automation adapter | https://github.com/FlaUI/FlaUI |
| Ollama | Local model runtime and model catalogue | https://github.com/ollama/ollama |
| whisper.cpp | Local speech recognition | https://github.com/ggml-org/whisper.cpp |
| Silero VAD | Voice activity detection | https://github.com/snakers4/silero-vad |
| Kokoro | Local speech synthesis; check voice/model terms | https://github.com/hexgrad/Kokoro-82M |
| MCP C# SDK | Typed MCP client/server integration | https://github.com/modelcontextprotocol/csharp-sdk |
| CesiumJS | 3D globe and geospatial view | https://github.com/CesiumGS/cesium |
| Docling | Document parsing and understanding | https://github.com/docling-project/docling |
| Home Assistant | Smart-home integration API | https://github.com/home-assistant/core |
| FFmpeg | Media processing, subject to build/license configuration | https://github.com/FFmpeg/FFmpeg |
| Windows-MCP | Reference for Windows computer-use adapter; inspect permissions and threat model | https://github.com/CursorTouch/Windows-MCP |
| PowerToys | Windows UX/window-management reference, not a dependency by default | https://github.com/microsoft/PowerToys |

## Integration order and acceptance criteria

1. Provider Hub: add/edit/remove provider profiles; support multiple named keys; enumerate models where provider API permits; validate connection; redact secrets; test OpenAI-compatible base URLs.
2. Voice: selectable ElevenLabs voice and model; local Whisper/Silero/Kokoro adapters; interruption and Windows speech fallback; Hindi/English/Hinglish tests.
3. Vision: explicit screen/webcam capture permission, visible capture state, active-window context, OCR, user-controlled retention, sensitive-field redaction.
4. Windows automation: allow-listed actions through Guardian; UIA first, OCR fallback; visible WebView2 window; separate “Exit ITACHI” and confirmation-gated Windows power menu.
5. Skill Forge/Auto-Heal: manifest schema, static validation, package signing/hash, restricted sandbox, tests, approval, atomic activation, version history, rollback; repair suggestions must be reviewed before applying.
6. Research and media: sourced research, provenance, image rights, subtitles and silence detection; original scripts/assets only.
7. Documents/maps/integrations: file format tests, map data provider terms, Spotify API terms, Home Assistant/Tuya credentials and local-network permissions.
8. Android and sync: authenticated pairing, encrypted payloads, minimal permissions, revocation and device unlink.
9. Release: clean Windows 10/11 VM install, upgrade/uninstall, service lifecycle, startup/shutdown, no orphan processes, offline mode, secret redaction, regression tests, signed installer if signing certificate is available.

## Not in scope for unsafe automation

No unrestricted shell, arbitrary process killing, unattended destructive file operations, hidden surveillance, credential extraction, or unconfirmed operating-system shutdown. High-impact actions must remain owner-approved and reversible where possible.

## Licensing note

The Brahma AI Evo repository uses a source-available personal-use license described in its repository. Do not copy or redistribute its source, assets, or derivative code into ITACHI without separate written permission. Implement compatible capabilities independently and comply with each dependency's license.
