# Auto-Heal: safe diagnostic foundation

The first Auto-Heal stage records bounded diagnostic incidents. It does not attempt to repair the running application.

## Implemented

`Itachi.Core.Diagnostics.AutoHealMonitor`:

- Captures operation, component, exception type, sanitized message and a bounded stack trace.
- Produces a stable SHA-256-derived fingerprint for grouping recurring failures.
- Keeps at most 100 recent incidents in memory.
- Redacts common API-key, token, password and bearer-token patterns.
- Redacts common Windows and Unix user-path patterns.
- Exposes immutable incident records and a bounded recent-incident snapshot.

## Safety boundary

This stage intentionally does **not**:

- modify source files or binaries;
- run shell commands or generated code;
- install packages or restart processes;
- upload diagnostic data;
- suppress or replace the assistant's normal exception handling.

## Next stages

1. Connect incident capture to the service's existing error-handling and logging paths.
2. Add an opt-in diagnosis provider that receives only sanitized incident data.
3. Generate a proposed patch as a reviewable diff, never apply it automatically.
4. Run tests in a disposable, restricted environment with resource limits.
5. Require explicit owner approval before applying a patch or restarting ITACHI.
6. Keep a backup and provide verified rollback, with an append-only audit event for every transition.

The monitor is a capture layer, not a complete self-healing system. The existing ITACHI interface remains unchanged in this stage.
