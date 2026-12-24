# Skill Forge: staged implementation

This document describes the first code-backed foundation for the Skill Forge feature.

## Current implementation

`Itachi.Core/Skills/SkillForge.cs` currently:

- Parses a JSON skill manifest.
- Validates the skill id, display name, semantic version, and entry-point path.
- Rejects entry points that escape the package directory (path traversal).
- Rejects unknown permission names.
- Requires an explicit owner approval decision for elevated permissions.
- Computes SHA-256 hashes for package files so later audit records can identify exact content.
- Returns a review state; it does not execute skill code.

## Permission vocabulary

- `read.files`
- `write.files`
- `read.screen`
- `control.input`
- `network.http`
- `microphone`
- `camera`
- `system.launch`

Unknown permissions fail closed. File writes, input control, network access, microphone, camera, and launching applications require owner approval before the package can proceed to sandbox testing.

## Deliberate security boundary

A skill must not be loaded into the assistant process just because its manifest is valid. The next stages must be implemented separately:

1. A restricted sandbox runner with time, memory, filesystem, and network limits.
2. A test harness that records pass/fail output and resource use.
3. A review screen in the existing ITACHI settings UI, preserving its current design.
4. A signed approval record bound to the package hash and requested permissions.
5. Atomic activation, version history, disable, and rollback.
6. Audit events for import, review, approval, test, activation, and rollback.

Until those stages exist, `ReadyForSandboxTests` means only that static manifest review passed. It is not permission to execute the skill.

## Package manifest example

```json
{
  "id": "calendar-helper",
  "name": "Calendar Helper",
  "version": "1.0.0",
  "entryPoint": "skill.json",
  "permissions": ["read.files"],
  "description": "A sample metadata-only skill package."
}
```

The current implementation is a foundation, not a finished dynamic plugin system. It intentionally does not copy code from the separately licensed Brahma Evo repository.
