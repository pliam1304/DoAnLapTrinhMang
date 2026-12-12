---
id: p4-b-alert-adapter-status
title: P4-B — Alert capability seam status
---

# P4-B — Alert capability seam status

Ngày: **11/12/2026**

## Scope delivered

Added only the native-alert capability boundary; input-lock, capture and shutdown contracts are unchanged.

- Added `IAlertAdapter` and `AlertDisplayResult` alongside the P4-A adapter seam.
- `SimulatedAlertAdapter` returns `Applied`; the existing JPEG overlay and delayed `ALERT_READ` success remain simulator behavior.
- `UnsupportedAlertAdapter` returns `unsupported-real-alert-ui`; no native window/API is called.
- `RemoteControlExecutor` now checks the alert adapter before starting `StartAlert` or publishing overlay state.

## ACK semantics

`CMD_ALERT` has no separate success ACK in the current wire contract. For a real Agent without native UI:

- disposition is `Rejected`;
- no active alert overlay is started;
- when `RequireAck=true`, the only emitted report is a failed `ALERT_READ` with the unsupported code;
- when `RequireAck=false`, no `ALERT_READ` is emitted.

For simulator Agents, the adapter returns `Applied`, `StartAlert` keeps the existing non-blocking overlay and delayed successful `ALERT_READ` path. Duplicate/attempt handling remains in the existing dedup ledger.

## Evidence

Added `RealAlertWithoutNativeUiFailsAsAlertReadAndDoesNotStartOverlay` to `RemoteControlExecutorTests`. Focused Release result: **32/32 passed** with `-m:1 -p:UseSharedCompilation=false`.

Follow-up review gaps are now covered: adapter failure is stored as terminal failure, so a duplicate real ALERT replays only failed `ALERT_READ`; and `RequireAck=false` gates conflict/capacity rejection paths so they emit no `ALERT_READ`. Regressions `RealAlertFailureDuplicateStaysFailedAndDoesNotStartOverlay` and `AlertNoAckConflictAndCapacityDoNotEmitAlertRead` are included. Focused Release rerun: **34/34 passed**.

This is a capability seam and simulator/unsupported proof only. P4 Windows acceptance still requires a native adapter, interactive-session/permission checks, visible UI evidence and a separate Windows test machine.
