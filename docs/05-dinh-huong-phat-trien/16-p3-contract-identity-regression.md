---
id: p3-contract-identity-regression
title: P3 — Reject custom Agent identity without server mapping
---

# P3 — Reject custom Agent identity without server mapping

Ngày: **11/12/2026**

## Finding

The Agent accepted a configured `PHONGMAY_AGENT_IDENTITY`, while the Server always derived the expected peer identity as `urn:phongmay:agent:{ClientId}`. A custom identity could therefore pass local config parsing and certificate loading, then fail the Server mTLS identity check late during connect. No identity manifest exists to map custom values.

## Source/Graph evidence

- Fresh local Graphify AST extraction (code-only, `/private/tmp/graphify-source-audit`) identifies `QuanLyPhongMayRuntimeConfig`, `SecurityStartupLoader`, `TcpClientAgent`, `ClientSession` and `TcpControlServer` as the relevant security/network path. The checked-in graph was not used as freshness source because it points to the old `src/Nega.*` tree.
- Server mapping: `src/QuanLyPhongMay.Common/Security/SecurityStartupLoader.cs:40-62` constructs `ExpectedClientIdentity` as `urn:phongmay:agent:{clientId}`.
- Agent configuration: `SecurityStartupLoader.LoadAgent` reads `AgentIdentityType`/`AgentIdentity` at `:88-98`; `Program.Main` calls it before starting the Agent at `src/QuanLyPhongMay.Agent/Program.cs:70,93`.
- TLS enforcement occurs later in `ClientSession`/`TcpClientAgent`; accepting an unmapped custom value was therefore a late failure rather than startup validation.

## Change

`LoadAgent` now derives one canonical URI identity and rejects a non-empty configured value unless it exactly equals `urn:phongmay:agent:{clientId}`; a non-`uri` identity kind is rejected too. The rejection occurs after profile validation but before CA/certificate loading, listener/connect creation, or any network side effect. The default path uses the same helper, so default behavior is unchanged.

## Regression

`tests/QuanLyPhongMay.Tests/SecurityStartupLoaderTests.cs:97` adds `LanCustomAgentIdentityMismatchFailsBeforeCertificateLoad`, plus positive-default and wrong-kind coverage:

- supplies LAN config with a deliberately unmapped custom URI;
- points certificate paths at missing files;
- asserts the canonical identity error is returned;
- asserts the error is not a later CA-loading error.
- confirms an empty configured value follows the canonical URI default;
- confirms `AgentIdentityType=dns` is rejected even when its value text is the canonical URI.

This proves the contract is rejected at startup and does not silently broaden the server mapping contract.

## Verification status

`git diff --check` passes. After the Release baseline completed (`264 pass, 2 unrelated lifecycle/watchdog failures`), the targeted command `dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj -c Release --no-restore --filter FullyQualifiedName~SecurityStartupLoaderTests -m:1 -p:UseSharedCompilation=false` passed **11/11**. No commit was created.

## Follow-up boundary

If custom Agent identities are required later, add an explicit signed/provisioned identity manifest shared by Server and Agent, then replace this rejection with manifest lookup plus dedicated wrong-map/rotation tests. Do not loosen this guard by accepting arbitrary URI/DNS values.
