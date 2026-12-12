---
id: p4-a-input-lock-adapter-status
title: P4-A — Input lock capability seam status
---

# P4-A — Input lock capability seam status

Ngày: **11/12/2026**

## Scope delivered

Implemented only the smallest input lock/unlock seam; capture, alert and shutdown remain backlog.

- Added `IInputLockAdapter` and `InputLockResult` in `src/QuanLyPhongMay.Agent/Control/InputLockAdapter.cs`.
- `SimulatedInputLockAdapter` explicitly returns `Applied` without touching host input.
- `UnsupportedInputLockAdapter` explicitly returns `unsupported-real-input-lock` for real Agents; no OS hook was added.
- `RemoteControlExecutor` selects the adapter from existing `isSimulated` behavior, while allowing a test/host adapter injection at the end of the existing constructor API.
- LOCK/UNLOCK now updates fail-safe state and emits a successful ACK only after adapter `Applied`. Unsupported real input returns a failed ACK and leaves the state unchanged.
- Fail-safe unlock updates the Agent snapshot only when the adapter confirms `Applied`; an unsupported real OS cannot be reported as unlocked by policy state alone.
- Dedup/attempt behavior and wire payloads remain unchanged. `TcpClientAgent` still owns the single fail-safe snapshot.

## Evidence and tests

Added meaningful tests in `RemoteControlExecutorTests`:

- simulated lock/unlock remains successful;
- real Agent with no OS adapter is rejected with `unsupported-real-input-lock`, no success ACK, and no state change;
- duplicate LOCK invokes the adapter once;
- existing fail-safe simulator test still unlocks the simulated workstation.

Targeted Release result: **31/31 passed** for `RemoteControlExecutorTests` using `-m:1 -p:UseSharedCompilation=false`.

The related `TcpClientAgentWatchdogTests` invocation did not produce a terminal result within the wait window and was stopped; it is not claimed as pass. Full Release validation remains for the audit owner after this targeted change.

## P4 boundary retained

`Applied` now means the selected adapter confirmed the side-effect seam, not merely that an in-memory snapshot or simulated JPEG overlay changed. A Windows adapter still needs a separate implementation and acceptance on a disposable Windows interactive session, covering permission, unsupported session, native error, lock/unlock verification and fail-safe recovery. Capture/alert/shutdown semantics remain documented in report18 and are not changed here.
