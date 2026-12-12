# Graph Report - DoAnLapTrinhMang  (2026-12-11)

## Corpus Check
- 188 files · ~204,758 words
- Verdict: corpus is large enough that graph structure adds value.
- Unclassified: 6 file(s) not represented in the graph (top: .css 2, .ico 2, .example 1)

## Summary
- 1749 nodes · 5419 edges · 94 communities (77 shown, 17 thin omitted)
- Extraction: 72% EXTRACTED · 28% INFERRED · 0% AMBIGUOUS · INFERRED: 1507 edges (avg confidence: 0.85)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- Test Fixtures & Protocol Types
- .NET Project Namespaces
- TCP Agent Lifecycle
- Reconnect Backoff & Watchdog
- Dashboard Web UI
- Docusaurus Website Dependencies
- Server API & Auth
- Handshake Payload Model
- Lock Command & Fail-safe
- Pending Command Registry
- Pending Queue Structures
- Docs Deploy CI Workflow
- JPEG Encoder
- Test & Acceptance Status
- Command Dedup Records
- Telemetry & Stream Config
- Shutdown Command Executor
- Packet Framing & Envelopes
- Agent Fail-safe State
- Retry Ledger & Registry
- Emergency Alert Executor
- Simulated Workstation Host
- Lock ACK & Callbacks
- System Architecture Spec
- Pending ACK Outcomes
- xUnit Test Suites
- Runtime Config & Env
- Solution & NuGet Build
- Retry Decision Policy
- Handover Docs & Tech Debt
- Pending Registration Entries
- Agent Connection Loops
- Retry Descriptor & Trust Plan
- Protocol Invariants & Conflation
- Retry Reservation Lease
- Fail-safe Risk Analysis
- Session Hardening P0/P1
- Commit History & Overview
- Session Identity & MSBuild Incidents
- Handshake Gate & ACK Identity
- Agent Idempotency & Coordination
- QR SVG Generator
- Lock Command Family
- Exam Mode Two Roles
- Architecture Evaluation & Optimization
- UDP Announce Model
- Retry Reservation Outcomes
- RBAC & Security Matrix
- Session Lifecycle Tests
- Agent Dedup Ledger
- Agent-Server Integration Tests
- Attempt Wire Contract
- WorkBuddy Assessment & Test Plan
- P0-P6 Delivery Tracker
- Agent Frame Sender Loop
- Screen Capture Service
- Command Receiver Loop
- Project Overview & Requirements
- ACK/Retry Contract Design
- ACK Ownership Ledger
- Heartbeat PONG Timeout
- Agent TCP Lifecycle Ownership
- Development Roadmap K0-K5
- LatestFrameSlot Implementation
- Packet Auth Helper
- F02 Stream & Architecture Report
- Handshake Deadline & Concurrency
- WB-04 Review Findings
- WB-05 Dispatch Review
- UDP Discovery Service
- Presentation Outline & Evidence
- UDP Discovery Agent
- Discovery Message Model
- Liveness Watchdog & Fail-safe
- Fail-safe Clock Split
- WB-10R Registration Fixes
- Benchmark Data Conventions
- Subnet Broadcast Helper
- Dedup Decisions
- Telemetry Tests & Env
- ACK Snapshot Registry
- Docusaurus TS Config
- Nega Logo Assets
- Evidence Index Conventions
- Technical Notes & Ports
- Command Dispositions
- Command Families
- Testing Log & Checklist
- Docusaurus Sidebar Config
- First Frame 404 Incident
- Bug Report Template
- Work Session Template
- Idea Template

## God Nodes (most connected - your core abstractions)
1. `WorkstationRegistry` - 134 edges
2. `TelemetryService` - 133 edges
3. `LockInputPayload` - 75 edges
4. `TcpClientAgent` - 67 edges
5. `RemoteControlExecutor` - 62 edges
6. `AckResponsePayload` - 62 edges
7. `ClientSession` - 61 edges
8. `TcpControlServer` - 49 edges
9. `TcpSessionLifecycleTests` - 44 edges
10. `PendingCommandLedger` - 39 edges

## Surprising Connections (you probably didn't know these)
- `Fail-safe unlock: mất kết nối/timeout thì mở khóa` --references--> `RemoteControlExecutor`  [INFERRED]
  docs/05-dinh-huong-phat-trien/05-hop-dong-ack-replay-va-retry.md → src/Nega.Agent/Control/RemoteControlExecutor.cs
- `Thiết kế TLS/mTLS cho TCP control + discovery` --references--> `NegaRuntimeConfig`  [INFERRED]
  docs/05-dinh-huong-phat-trien/08-p3a-thiet-ke-trust-tls-fail-closed.md → src/Nega.Common/Security/NegaRuntimeConfig.cs
- `Hiện trạng WorkBuddy: agent + server + dashboard` --references--> `UdpDiscoveryService`  [INFERRED]
  docs/05-dinh-huong-phat-trien/01-khao-sat-hien-trang-workbuddy.md → src/Nega.Server/Discovery/UdpDiscoveryService.cs
- `ACK gate theo identity + pending ledger + timeout + telemetry` --references--> `PendingCommandLedger`  [INFERRED]
  docs/04-ban-giao/03-outline-thuyet-trinh-8-10-slide.md → src/Nega.Server/TcpServer/PendingCommandLedger.cs
- `Hiện trạng WorkBuddy: agent + server + dashboard` --references--> `TcpControlServer`  [INFERRED]
  docs/05-dinh-huong-phat-trien/01-khao-sat-hien-trang-workbuddy.md → src/Nega.Server/TcpServer/TcpControlServer.cs

## Import Cycles
- None detected.

## Hyperedges (group relationships)
- **Bộ 7 chức năng cốt lõi F01-F07 của Nega** — docs_01_dac_ta_ung_dung_chuc_nang_f01_tu_dong_nhan_dien_udp_lan_f01_udp_discovery, docs_01_dac_ta_ung_dung_chuc_nang_f02_truyen_luong_jpeg_tcp_va_zoom_hd_f02_jpeg_streaming, docs_01_dac_ta_ung_dung_chuc_nang_f03_khoa_chuot_ban_phim_fail_safe_f03_input_lock, docs_01_dac_ta_ung_dung_chuc_nang_f04_thong_bao_khan_va_xac_nhan_ack_f04_emergency_alert, docs_01_dac_ta_ung_dung_chuc_nang_f05_tat_may_tu_xa_va_safe_mode_f05_remote_shutdown, docs_01_dac_ta_ung_dung_chuc_nang_f06_cap_tai_khoan_phan_quyen_va_qr_code_f06_account_provisioning, docs_01_dac_ta_ung_dung_chuc_nang_f07_cum_gia_lap_va_telemetry_f07_simulator_cluster [EXTRACTED 1.00]
- **Tầng giao thức và trạng thái cốt lõi của Nega** — docs_01_dac_ta_ung_dung_03_giao_thuc_va_du_lieu_packetframer_0xaa55, docs_01_dac_ta_ung_dung_03_giao_thuc_va_du_lieu_packettype_enum, docs_01_dac_ta_ung_dung_03_giao_thuc_va_du_lieu_udp_discovery_schema, docs_01_dac_ta_ung_dung_03_giao_thuc_va_du_lieu_in_memory_state_model, docs_01_dac_ta_ung_dung_02_kien_truc_he_thong_multi_plane_topology, docs_01_dac_ta_ung_dung_06_quy_chuan_lap_trinh_concurrency_rules [INFERRED 0.85]
- **Chuỗi công việc gia cố tầng mạng Nega (P0-P2d2)** — _workbuddy_ai_memory_2026_12_06_tcp_session_lifecycle_hardening, _workbuddy_ai_memory_2026_12_06_handshake_gate_ack_binding, _workbuddy_ai_memory_2026_12_07_send_timeout_dispatch_concurrency, _workbuddy_ai_memory_2026_12_07_pending_command_ledger, _workbuddy_ai_memory_2026_12_08_two_clock_failsafe, _workbuddy_ai_memory_2026_12_09_lock_ack_race, _workbuddy_ai_memory_2026_12_10_attempt_correlation [INFERRED 0.85]
- **Chuỗi gia cố vòng đời phiên TCP WB-02 đến WB-06** — docs_03_nhat_ky_va_minh_chung_nguyen_log_01_tien_trinh_2026_12_06_wb_02_work_item_wb02, docs_03_nhat_ky_va_minh_chung_nguyen_log_01_tien_trinh_2026_12_06_wb_03_work_item_wb03, docs_03_nhat_ky_va_minh_chung_nguyen_log_01_tien_trinh_2026_12_07_wb_04_work_item_wb04, docs_03_nhat_ky_va_minh_chung_nguyen_log_01_tien_trinh_2026_12_07_wb_05_work_item_wb05, docs_03_nhat_ky_va_minh_chung_nguyen_log_01_tien_trinh_2026_12_08_wb_06_work_item_wb06 [EXTRACTED 1.00]
- **Bộ tối ưu truyền tải của Nega** — docs_02_ket_qua_dat_duoc_03_toi_uu_hieu_nang_latest_frame_slot, docs_02_ket_qua_dat_duoc_03_toi_uu_hieu_nang_adaptive_stream_mode, docs_02_ket_qua_dat_duoc_03_toi_uu_hieu_nang_tcp_nodelay, docs_02_ket_qua_dat_duoc_03_toi_uu_hieu_nang_ema_telemetry_smoothing, docs_02_ket_qua_dat_duoc_03_toi_uu_hieu_nang_pure_csharp_codecs [EXTRACTED 1.00]
- **Luồng đồng thuận thi cử hai vai trò F08** — docs_01_dac_ta_ung_dung_chuc_nang_f08_dinh_huong_thi_cu_2_vai_tro_exam_room_roomcode, docs_01_dac_ta_ung_dung_chuc_nang_f08_dinh_huong_thi_cu_2_vai_tro_preflight_check, docs_01_dac_ta_ung_dung_chuc_nang_f08_dinh_huong_thi_cu_2_vai_tro_permission_consent, docs_01_dac_ta_ung_dung_chuc_nang_f08_dinh_huong_thi_cu_2_vai_tro_consent_handshake, docs_01_dac_ta_ung_dung_chuc_nang_f08_dinh_huong_thi_cu_2_vai_tro_auto_revoke [EXTRACTED 1.00]
- **Chuỗi hardening fail-safe/watchdog Agent OC-05 → OC-05R4** — docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_08_oc_05_liveness_watchdog, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_08_oc_05r_command_disposition, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_08_oc_05r2_on_lock_applied_before_ack, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_09_oc_05r3_failsafe_state_snapshot, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_09_oc_05r4_single_lock_state_source [INFERRED 0.95]
- **Các lớp bảo vệ toàn vẹn phiên TCP (handshake, ledger ACK, heartbeat, lifetime)** — docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_06_wb_03_handshake_gate, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_07_oc_01_ledger_ownership, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_07_oc_03_single_pending_probe, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_08_oc_04r_lifetime_cts, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_08_oc_05_liveness_watchdog [INFERRED 0.85]
- **Tính đúng đắn sổ chống lặp Agent và sổ lệnh chờ ACK phía Server** — docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_07_oc_01_ledger_ownership, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_07_oc_01_pendingcommandledger, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_07_oc_02_agent_dedup_ledger, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_07_oc_02r_invalid_id_rejection, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_08_wb_06_pending_command_ledger [INFERRED 0.85]
- **Luồng reconnect backoff và nhận diện phiên khỏe** — docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_09_oc_06_reconnect_backoff_policy, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_09_oc_06_healthy_session_definition, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_09_oc_06r_stable_traffic_span, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_09_oc_06_immutable_endpoint_record, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_09_oc_06_failsafe_watchdog_independence [INFERRED 0.85]
- **Luồng reserve retry nguyên tử qua lifecycle session** — docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_t4_retry_decision_policy, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_sub_05_retry_reservation_coordinator, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_sub_05r_lifecycle_lease, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_sub_05r3_ledger_gate_lifecycle_check, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_review_sub_05r4_01_stop_clear_fail_closed [INFERRED 0.85]
- **Luồng ownership ACK theo generation phiên** — docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_review_sub_01_03_t23_duplicate_ack_contract, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_review_sub_01_03_ack_ownership_finding, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_review_sub_04_01_same_attempt_reclaim, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_review_sub_04r_01_connection_generation_ownership, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_review_sub_04r_01_reply_snapshot_atomic_tuple, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_sub_04_command_record_owner_generation [INFERRED 0.85]
- **Pipeline retry P2d2: attempt trên wire → cổng attempt → descriptor → registration → cleanup theo attempt → endpoint** — docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_wb_09_attempt_wire, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_wb_09_attempt_gate, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_wb_10_retry_descriptor_registry, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_10_wb_10r_registration_identity, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_2026_12_11_review_p2d2_final_remove_expected_attempt, docs_03_nhat_ky_va_minh_chung_nguyen_log_04_kiem_thu_sub_06_t5_draft_retry_endpoint [INFERRED 0.85]
- **Danh mục củng cố Nega: bảo mật ứng dụng, hook OS, nợ kỹ thuật và trust/TLS** — docs_04_ban_giao_01_ban_giao_ky_thuat_security_layers, docs_04_ban_giao_01_ban_giao_ky_thuat_tech_debt_p0, docs_04_ban_giao_01_ban_giao_ky_thuat_os_lock_gap, docs_04_ban_giao_01_ban_giao_ky_thuat_tech_debt_p2, docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_p3a, docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_acceptance [INFERRED 0.75]
- **Bộ mẫu nhật ký nguyen-log: đo đạc, lỗi, phiên làm việc, phiên test, ý tưởng** — docs_03_nhat_ky_va_minh_chung_nguyen_log__templates_mau_do_dac_du_lieu_overview, docs_03_nhat_ky_va_minh_chung_nguyen_log__templates_mau_loi_va_khac_phuc_overview, docs_03_nhat_ky_va_minh_chung_nguyen_log__templates_mau_phien_lam_viec_overview, docs_03_nhat_ky_va_minh_chung_nguyen_log__templates_mau_phien_test_overview, docs_03_nhat_ky_va_minh_chung_nguyen_log__templates_mau_y_tuong_overview [INFERRED 0.85]
- **ACK/replay/retry contract flow: Sent→Applied, attempt descriptor, policy, reservation** — docs_05_dinh_huong_phat_trien_05_hop_dong_ack_replay_va_retry_ack_semantics, docs_05_dinh_huong_phat_trien_05_hop_dong_ack_replay_va_retry_attempt_descriptor, docs_05_dinh_huong_phat_trien_05_hop_dong_ack_replay_va_retry_retry_decision_policy, docs_05_dinh_huong_phat_trien_05_hop_dong_ack_replay_va_retry_retry_reservation_coordinator, docs_05_dinh_huong_phat_trien_05_hop_dong_ack_replay_va_retry_idempotency_fingerprint, src_nega_server_tcpserver_pendingcommandledger_nega_server_tcpserver_pendingcommandledger, src_nega_server_tcpserver_retrydecisionpolicy_nega_server_tcpserver_retrydecisionpolicy, src_nega_server_tcpserver_retryreservationcoordinator_nega_server_tcpserver_retryreservationcoordinator [INFERRED 0.95]
- **P3a trust boundary stack: threat model, TLS/mTLS, rotation, fail-closed enforcement** — docs_05_dinh_huong_phat_trien_08_p3a_thiet_ke_trust_tls_fail_closed_threat_model, docs_05_dinh_huong_phat_trien_08_p3a_thiet_ke_trust_tls_fail_closed_tls_mtls_design, docs_05_dinh_huong_phat_trien_08_p3a_thiet_ke_trust_tls_fail_closed_cert_rotation, docs_05_dinh_huong_phat_trien_08_p3a_thiet_ke_trust_tls_fail_closed_fail_closed, src_nega_common_security_packetauthhelper_nega_common_security_packetauthhelper, src_nega_common_security_negaruntimeconfig_nega_common_security_negaruntimeconfig [INFERRED 0.85]
- **Single Nega brand logo replicated across repo, server web root, and website** — nega_logo_mark, assets_logo, src_nega_server_wwwroot_assets_logo, website_static_img_logo [INFERRED 0.95]
- **Luồng demo local/simulated 5–7 phút** — docs_04_ban_giao_04_kich_ban_demo_local_5_7_phut_kich_ban_demo, docs_04_ban_giao_04_kich_ban_demo_local_5_7_phut_labsimulator, docs_04_ban_giao_04_kich_ban_demo_local_5_7_phut_safe_env_flags, docs_04_ban_giao_04_kich_ban_demo_local_5_7_phut_manual_server_fallback, docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_safe_mode, docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_full_test_suite_222 [INFERRED 0.85]
- **Chuỗi evidence UDP self-discovery** — docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_udp_broadcast_discovery, docs_04_ban_giao_04_kich_ban_demo_local_5_7_phut_udp_self_discovery_checklist, docs_04_ban_giao_05_ma_tran_yeu_cau_va_qa_workstationagentinstance_preseed, docs_04_ban_giao_04_kich_ban_demo_local_5_7_phut_manual_server_fallback, docs_04_ban_giao_05_ma_tran_yeu_cau_va_qa_f01_discovery [INFERRED 0.85]
- **Giới hạn nghiệm thu: TLS, OS thật, LAN** — docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_p3a_trust_tls_fail_closed, docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_hmac_fail_open, docs_04_ban_giao_04_kich_ban_demo_local_5_7_phut_os_real_checklist, docs_04_ban_giao_05_ma_tran_yeu_cau_va_qa_p4_p5_real_os_lan, docs_04_ban_giao_02_bao_cao_ngan_2026_12_11_blocked_env [INFERRED 0.75]

## Communities (94 total, 17 thin omitted)

### Community 0 - "Test Fixtures & Protocol Types"
Cohesion: 0.10
Nodes (21): PingPongPayload, IsPong, SentAtUnixMs, TelemetryService, CommandsSentCount, TcpFramesCount, UdpPacketsCount, WorkstationRegistry (+13 more)

### Community 1 - ".NET Project Namespaces"
Cohesion: 0.05
Nodes (35): Nega.Agent.Discovery, Nega.Agent.TcpClient, Nega.Server.State, Nega.Server.Discovery, Nega.Agent, Nega.Tests, Nega.Agent.Capture, Nega.Server.Bridge (+27 more)

### Community 2 - "TCP Agent Lifecycle"
Cohesion: 0.09
Nodes (12): AckAttemptContractTests, RetryReservationSub05RReviewTests, ReviewClock, Elapsed, UtcNow, FakeServer, Port, TcpClientAgentLifecycleTests (+4 more)

### Community 3 - "Reconnect Backoff & Watchdog"
Cohesion: 0.06
Nodes (35): OC-06 / P2c4 — Reconnect backoff có trần và jitter, Endpoint (IP, port) bất biến qua UpdateDiscoveredServer, OC-06R — Reset backoff chỉ khi traffic trải qua khoảng ổn định, TcpConnection.LastValidInboundTicks, Seam SessionSpanForTest / Stopwatch.GetElapsedTime(first,last), Codex review OC-05R3 — chưa nghiệm thu P2c3, Codex review OC-05R4 — nghiệm thu P2c3 trong phạm vi loopback, Codex review OC-06 — chưa nghiệm thu P2c4 (+27 more)

### Community 4 - "Dashboard Web UI"
Cohesion: 0.08
Nodes (53): Kiến trúc Agent–Server–Web: UDP discovery, TCP control, HTTP dashboard, Dashboard SPA markup — Nega Server web root, Điều khiển: lock/unlock, alert, shutdown từ dashboard, Layout shell: topbar, trạng thái kết nối, sidebar telemetry, 5 modal: share/invite, zoom, alert, shutdown, admin PIN, Nhãn cổng UDP 9999, TCP 8888, HTTP 5050, Simulator: 0/3/5/8/12 máy, UDP scan, Lọc ALL/Online/Locked/Offline và tìm kiếm (+45 more)

### Community 5 - "Docusaurus Website Dependencies"
Cohesion: 0.06
Nodes (45): clsx, @docusaurus/core, @docusaurus/module-type-aliases, @docusaurus/preset-classic, @docusaurus/theme-mermaid, @docusaurus/types, @mdx-js/react, prism-react-renderer (+37 more)

### Community 6 - "Server API & Auth"
Cohesion: 0.08
Nodes (24): ServerApiEndpoints, AccountManager, ActiveSessionInfo, DisplayName, ExpiresAtUtc, Role, SessionId, Username (+16 more)

### Community 7 - "Handshake Payload Model"
Cohesion: 0.06
Nodes (35): HandshakePayload, AuthTag, ClientId, Hostname, IpAddress, IsSimulated, OsDescription, ScreenHeight (+27 more)

### Community 8 - "Lock Command & Fail-safe"
Cohesion: 0.25
Nodes (9): LockInputPayload, Attempt, CommandId, FailSafeUnlockSeconds, Locked, Message, FakeServer, Port (+1 more)

### Community 9 - "Pending Command Registry"
Cohesion: 0.08
Nodes (26): PendingCommandRegistration, Id, Terminal, Key, ClientId, CommandId, RetryDescriptor, Actor (+18 more)

### Community 10 - "Pending Queue Structures"
Cohesion: 0.09
Nodes (20): Key, ClientId, CommandId, PendingCommandLedger, BeforeInsertOverride, Capacity, Count, ResultCapacity (+12 more)

### Community 11 - "Docs Deploy CI Workflow"
Cohesion: 0.06
Nodes (36): name, runs-on, steps, concurrency, cancel-in-progress, group, environment, name (+28 more)

### Community 12 - "JPEG Encoder"
Cohesion: 0.08
Nodes (9): BitWriter, SimpleJpegEncoder, ChunkedReadStream, CanRead, CanSeek, CanWrite, Length, Position (+1 more)

### Community 13 - "Test & Acceptance Status"
Cohesion: 0.10
Nodes (33): ACK/telemetry, Báo cáo ngắn & trạng thái nghiệm thu 11/12/2026, BLOCKED_ENV, Dashboard ASP.NET Core, Full test suite 222/222 (local), HMAC empty-key fail-open branch, P2d2 T5 HTTP auth matrix, JPEG stream (+25 more)

### Community 14 - "Command Dedup Records"
Cohesion: 0.13
Nodes (13): CommandRecord, CompletedAt, Fingerprint, OwnerGeneration, ReplyAttempt, ReplyCallback, Running, RemoteControlExecutor (+5 more)

### Community 15 - "Telemetry & Stream Config"
Cohesion: 0.14
Nodes (6): ClientSession, ClientId, IsClosedForRetry, LastAcceptedProbeId, RemoteIp, WriteOverride

### Community 16 - "Shutdown Command Executor"
Cohesion: 0.17
Nodes (10): ShutdownCommandPayload, Action, Attempt, CommandId, DelaySeconds, DryRun, Reason, FakeClock (+2 more)

### Community 17 - "Packet Framing & Envelopes"
Cohesion: 0.10
Nodes (14): PacketEnvelope, Payload, Type, PacketFramer, PacketType, Ack, CmdAlert, CmdLockInput (+6 more)

### Community 18 - "Agent Fail-safe State"
Cohesion: 0.08
Nodes (22): FailSafeState, ServerEndpoint, TcpClientAgent, ActiveWriteLockForTest, CaptureLoopRunningForTest, ConnectionAttemptsForTest, ControlExecutor, EffectiveFailSafeUnlockSecondsForTest (+14 more)

### Community 19 - "Retry Ledger & Registry"
Cohesion: 0.14
Nodes (11): RetryDescriptorSeed, RetryReservationCoordinator, BeforeRegisterOverride, TcpControlServer, AfterRegisterOverride, BoundPort, ExpiryLoopForTest, LedgerForTest (+3 more)

### Community 20 - "Emergency Alert Executor"
Cohesion: 0.17
Nodes (11): EmergencyAlertPayload, AlertId, Attempt, CreatedAtUnixMs, Message, RequireAck, Severity, Title (+3 more)

### Community 21 - "Simulated Workstation Host"
Cohesion: 0.15
Nodes (11): WorkstationAgentInstance, ClientId, Hostname, IpAddress, IsConnected, IsLocked, IsSimulated, OsDescription (+3 more)

### Community 22 - "Lock ACK & Callbacks"
Cohesion: 0.15
Nodes (11): AckResponsePayload, Attempt, ClientId, CommandId, CommandType, CurrentLocked, Detail, Hostname (+3 more)

### Community 23 - "System Architecture Spec"
Cohesion: 0.18
Nodes (18): Khoảng trống nền tảng: TCP :8888 chưa TLS, Session 0 Windows, TCC macOS, Kiến Trúc Hệ Thống và Topology Mạng, Topology đa kênh UDP :9999 / TCP :8888 / HTTP :5050, Phân tầng logic Nega.Server (5 tầng), Đặc Tả Giao Thức Mạng và Mô Hình Dữ Liệu, Mô hình trạng thái bộ nhớ: WorkstationState, UserAccount, ActiveSessionInfo, AlertBroadcastRecord, Bảng mã lệnh PacketType 0x01-0x08, StatusBadge và TTL offline 10 giây (+10 more)

### Community 24 - "Pending ACK Outcomes"
Cohesion: 0.11
Nodes (18): PendingAckOutcome, Accepted, Duplicate, UnknownCommand, WrongAttempt, WrongSession, WrongType, PendingCommandResultKind (+10 more)

### Community 25 - "xUnit Test Suites"
Cohesion: 0.12
Nodes (14): SimpleJpegEncoderAndCaptureTests (5 case), LatestFrameSlotTests (3 case), PacketAuthHelperTests (5 case), PacketFramerTests (4 case), RemoteControlExecutorTests (4 case), WorkstationRegistryTests (5 case), Bộ kiểm thử xUnit Nega.Tests (34 test), Bộ lọc EMA làm mượt Telemetry (FPS/KBps) (+6 more)

### Community 26 - "Runtime Config & Env"
Cohesion: 0.12
Nodes (15): NegaRuntimeConfig, AdminPin, AllowRealOsCapture, AllowRealShutdown, BindHost, ClusterKey, Current, DefaultSimulatedCount (+7 more)

### Community 27 - "Solution & NuGet Build"
Cohesion: 0.16
Nodes (12): coverlet.collector (6.0.0), Microsoft.NET.Test.Sdk (17.8.0), xunit (2.5.3), xunit.runner.visualstudio (2.5.3), Microsoft.NET.Sdk.Web, net8.0, Microsoft.NET.Sdk, net8.0 (+4 more)

### Community 28 - "Retry Decision Policy"
Cohesion: 0.15
Nodes (14): RetryCapacityState, Available, Full, PendingExists, RetryDecision, RetryDecisionOutcome, Allowed, CachedFinal (+6 more)

### Community 29 - "Handover Docs & Tech Debt"
Cohesion: 0.21
Nodes (15): Lộ trình tối ưu 5 giai đoạn A-E, Nhật ký 2026-12-02: Đồ thị hoá dự án và bàn giao kỹ thuật, project-graph.html - Đồ thị phụ thuộc tương tác, Tài liệu bàn giao kỹ thuật (04-ban-giao), Solution 3 phân hệ Nega.Common / Nega.Server / Nega.Agent, Khung nhị phân TCP 0xAA55 (PacketFramer, header 7 byte), Design tokens HSL Dark/Light trong nega.css, Hệ Thống Thiết Kế UI/UX và Nega Dashboard (+7 more)

### Community 30 - "Pending Registration Entries"
Cohesion: 0.14
Nodes (13): Entry, Expected, ExpiresAt, Registration, Seen, Session, Spec, PendingCommandSpec (+5 more)

### Community 31 - "Agent Connection Loops"
Cohesion: 0.13
Nodes (10): TcpConnection, Endpoint, FirstValidInboundTicks, Generation, HasValidInbound, IsClosed, LastValidInboundTicks, Lifetime (+2 more)

### Community 32 - "Retry Descriptor & Trust Plan"
Cohesion: 0.16
Nodes (13): RetryDescriptorRegistry / RetryDescriptor — trần 128, tuổi 10 phút, Review tổng P2d2/T5 — 11/12/2026, Bước P3: threat model, trust boundary, TLS/pinning, fail-closed, PendingCommandLedger.Remove(expectedAttempt) — chống cleanup finalize nhầm generation, VERIFIED_LOCAL — phạm vi nghiệm thu loopback, SUB-06 / P2d2 T5 retry endpoint draft, RetryReservationCoordinator — reserve đúng một lần, POST /api/control/retry — endpoint retry chỉ nhận clientId + commandId (+5 more)

### Community 33 - "Protocol Invariants & Conflation"
Cohesion: 0.15
Nodes (14): LatestFrameSlot — conflation queue một phần tử, Khóa input chỉ là cờ RAM/overlay, chưa hook OS, Bàn Giao Kỹ Thuật — Nega, Tám loại gói tin 0x01–0x08, Polling 450 ms toàn bộ trạng thái — đòn bẩy hiệu năng, hướng SSE, Lộ trình tối ưu A–E, Ba lớp bảo mật: HMAC cụm LAN, cookie dashboard, cổng OS, Nega.Server tham chiếu Nega.Agent + LabSimulatorService in-process (+6 more)

### Community 34 - "Retry Reservation Lease"
Cohesion: 0.18
Nodes (4): RetryLifecycleLease, ServerPeer, ServerPeer, Stream

### Community 35 - "Fail-safe Risk Analysis"
Cohesion: 0.26
Nodes (11): VerifyTag fail-open khi ClusterKey rỗng, CommandDisposition - policy chỉ đổi khi Applied, Nhật ký 2026-12-08: OC-05R watchdog Agent và fail-safe, Hai đồng hồ fail-safe và grace phiên mới trong TcpClientAgent, TcpClientAgentServerIntegrationTests - Agent thật với TcpControlServer thật, Snapshot() trả (locked, applied) với _isLocked volatile, Nhật ký 2026-12-09: OC-05R2 race ACK khóa và tích hợp Agent-Server, F03 - Khóa Chuột / Bàn Phím và Cơ Chế Fail-Safe 30s (+3 more)

### Community 36 - "Session Hardening P0/P1"
Cohesion: 0.22
Nodes (14): P1b - Cổng handshake và ACK ràng buộc phiên, Nhật ký 2026-12-06: WB-01 khảo sát, WB-02/02R/03 gia cố phiên TCP, P0/P1a - Gia cố vòng đời phiên TCP, Nhật ký 2026-12-07: WB-05 deadline gửi, dispatch song song, WB-06 pending ledger, PendingCommandLedger - sổ lệnh chờ và cổng ACK, TcpSendTimeoutMs=2000 và MaxDispatchConcurrency=8, Attempt-based ACK correlation và WrongAttempt, Nhật ký 2026-12-10: WB-09/P2d2 Attempt trên payload và ACK (+6 more)

### Community 37 - "Commit History & Overview"
Cohesion: 0.15
Nodes (14): Hệ thống Nega (3 phân hệ), AccountManagerAndQrTests (6 case), Commit 631c87a — khởi tạo solution 3 phân hệ, Commit cfd1257 — icon, tài khoản phân quyền và QR, Quy ước thông điệp commit chuẩn hóa, Lịch sử commit nhánh main, Kho lưu trữ pliam1304/DoAnLapTrinhMang, TASK-01 — Thiết lập không gian nhật ký nguyen-log (+6 more)

### Community 38 - "Session Identity & MSBuild Incidents"
Cohesion: 0.19
Nodes (13): Sự cố 05 — MSBuild node reuse trong sandbox, Rủi ro build tăng dần của MSBuild khi hoàn nguyên file, P1a — Danh tính phiên TCP bất biến theo instance, _sessionGate — Đồng bộ dictionary phiên và registry, WB-02 — Hồ sơ kế thừa và P1a vòng đời phiên TCP, TcpTestHarness — Fixture kiểm thử TCP dùng chung, R1 — Handshake lặp đổi ClientId để lại ghost workstation, R2 — Fixture lấy cổng có khoảng trống probe (+5 more)

### Community 39 - "Handshake Gate & ACK Identity"
Cohesion: 0.21
Nodes (13): ACK ràng buộc ClientId của phiên, P1b — Cổng handshake (gói đầu phải là Handshake hợp lệ), TestEnvironment ModuleInitializer — Nạp cluster key cho test, WB-03 — P1b cổng handshake và ACK theo danh tính phiên, Deadline handshake 5000 ms tính từ lúc accept, Một hạn gửi 2000 ms cho cả chờ write lock và ghi frame, Tách WriteFrameAsync khỏi WritePacketAsync, Cổng ACK khớp (ClientId, CommandId, loại, phiên) (+5 more)

### Community 43 - "Exam Mode Two Roles"
Cohesion: 0.20
Nodes (11): Cảnh báo Anti-Cheat (Esc / Alt+Tab), Auto-Revoke (0x09 CmdSessionRevoke), Consent Handshake (0x09 CmdConsentApprove), Phòng thi và Mã phòng (RoomCode), Kiến trúc lai App Desktop và Web /join, Bảng Xin Cấp Quyền (Permission Consent), Pre-flight Check quyền hệ điều hành, Mô hình thi cử 2 vai trò (F08) (+3 more)

### Community 44 - "Architecture Evaluation & Optimization"
Cohesion: 0.23
Nodes (12): Tham số CLI Agent (--server, --simulate, --name, --ip), Đánh giá kiến trúc Nega tại commit 54eb871, Demo/Broadcast 1-tới-30 (UDP Multicast), Đối chiếu Veyon, LanSchool, NetSupport School, Epoptes, Điểm nghẽn GC và DCT trên Nega.Agent, Điểm nghẽn Web Polling 450 ms, Reverse Outbound Connect (Agent → Server :8888), Giai đoạn 1 — Tối ưu lõi hiệu năng và bảo mật LAN (+4 more)

### Community 45 - "UDP Announce Model"
Cohesion: 0.17
Nodes (12): UdpAnnounceMessage, AuthTag, ClientId, Hostname, IpAddress, IsLocked, IsSimulated, OsDescription (+4 more)

### Community 46 - "Retry Reservation Outcomes"
Cohesion: 0.17
Nodes (12): RetryReservationOutcome, CachedFinal, CapacityFull, CoalescedPending, DeniedAttempts, DeniedHorizon, DeniedKind, MissingDescriptor (+4 more)

### Community 47 - "RBAC & Security Matrix"
Cohesion: 0.31
Nodes (11): Ma trận phân quyền API với CanControl và IsHost, 4 lớp bảo mật: cookie HttpOnly, HMAC, mask identity, safe shutdown, Ma Trận Phân Quyền và Bảo Mật Hệ Thống, HMAC-SHA256 và anti-replay +/-120 giây, RBAC 3 vai trò Host / CoAdmin / Viewer, applyRolePermissionsToUi - ẩn thành phần theo vai trò, Security hygiene: FixedTimeEquals, SanitizeShutdownComment, safe-by-default, F05 - Tắt Máy Từ Xa Có Đếm Ngược, Hủy Lệnh và Safe Mode (+3 more)

### Community 48 - "Session Lifecycle Tests"
Cohesion: 0.24
Nodes (10): ACK ràng buộc danh tính phiên, Cổng handshake P1b, TEST-WB03 — Báo cáo kiểm thử cổng handshake và ACK theo phiên, TcpSessionLifecycleTests, TestEnvironment cluster key initializer, PendingCommandLedger (Server), ACK đến nhanh trong lúc ghi, Cổng ACK từ chối ACK giả/lặp/sai loại/sai phiên (+2 more)

### Community 49 - "Agent Dedup Ledger"
Cohesion: 0.25
Nodes (10): Sổ chống lặp phía Agent (dedup ledger), Ownership CTS countdown shutdown, Fingerprint và xung đột cùng ID khác nội dung, OC-02 / P2b2 — Chống thực thi lặp phía Agent, Từ chối ID null/rỗng/whitespace trước mọi tác động, Phân biệt JSON thiếu field với explicit-invalid, OC-02R — ID invalid không được bỏ qua sổ chống lặp, Finding: nhánh ID invalid thực thi ngoài ledger (+2 more)

### Community 50 - "Agent-Server Integration Tests"
Cohesion: 0.25
Nodes (10): TcpClientAgentServerIntegrationTests, Callback onLockApplied trước khi gửi ACK, OC-05R2 — Nhất quán trước await ACK và integration Agent ↔ TcpControlServer, Snapshot (Locked, Applied) đọc một lần, Callback liveness theo connection nguồn (_ackConnection), FailSafeState bất biến dưới _failSafeGate, OC-05R3 — Một snapshot fail-safe nhất quán, isLockedProvider cho RemoteControlExecutor (+2 more)

### Community 51 - "Attempt Wire Contract"
Cohesion: 0.22
Nodes (4): F1 — TryRegister chỉ trả bool, không phân biệt coalesce và sổ đầy, WB-09 — P2d2 T1–T2: attempt trên wire và cổng attempt, WB-10 — P2d2 T3: sổ descriptor retry hữu hạn, Graphify không dùng được → rà call site thủ công

### Community 52 - "WorkBuddy Assessment & Test Plan"
Cohesion: 0.20
Nodes (9): ACK gate theo identity + pending ledger + timeout + telemetry, Khảo sát hiện trạng WorkBuddy (WB-01), Hiện trạng WorkBuddy: agent + server + dashboard, Phát hiện P0-01…P2-10: lỗi protocol, thiếu ACK, rò rỉ tài nguyên, Kế hoạch kiểm thử T1–T15 cho hiện trạng, Báo cáo ngắn định hướng phát triển, Tóm tắt điều hành: nền tảng chạy được, thiếu bằng chứng diện rộng, Khuyến nghị: hoàn tất P3a, kiểm thử đa máy, đóng gói bàn giao (+1 more)

### Community 53 - "P0-P6 Delivery Tracker"
Cohesion: 0.25
Nodes (11): Theo dõi triển khai P0–P6, Hạng mục BLOCKED_ENV: cần môi trường đa máy/Windows thật, Nhật ký commit/CI làm bằng chứng triển khai, Phase tracker P0–P6 với trạng thái và commit, Work item OC-01…SUB-05 theo gói, Trạng thái bàn giao hiện tại, Ảnh chụp trạng thái từng gói P0–P6, Phân loại VERIFIED / VERIFIED_LOCAL / BLOCKED_ENV (+3 more)

### Community 56 - "Command Receiver Loop"
Cohesion: 0.20
Nodes (6): StreamConfigPayload, Fps, Height, Mode, Quality, Width

### Community 57 - "Project Overview & Requirements"
Cohesion: 0.29
Nodes (9): Tổng Quan Đề Tài và Yêu Cầu Hệ Thống, F08 - Mô hình thi cử 2 vai trò (Giám thị / Thí sinh), Bài toán truyền luồng ảnh và điều khiển song công, Bài toán Zero-Config Discovery qua UDP Broadcast, Permission Consent Handshake (2 vai trò thi cử), F06 - Cấp Tài Khoản Phân Quyền, Link Mời và QR Code SVG Offline, F06 - Cấp tài khoản phân quyền và link mời, Link mời 1 chạm ?invite=<InviteToken> (+1 more)

### Community 58 - "ACK/Retry Contract Design"
Cohesion: 0.36
Nodes (9): Mô hình băng thông: JPEG frame, FPS, số máy → tải LAN, Hợp đồng ACK, replay và retry (P2d2), Attempt/retry descriptor: attempt_id, fingerprint, deadline, trạng thái, Fingerprint + idempotency: chống thực thi trùng khi replay, Bất biến T1–T8 của hợp đồng ACK/retry, Replay window: từ chối packet cũ/tái sử dụng, RetryDecisionPolicy: quyết định retry theo lỗi, attempt, deadline, RetryReservationCoordinator: giữ chỗ capacity trước khi gửi lại (+1 more)

### Community 59 - "ACK Ownership Ledger"
Cohesion: 0.33
Nodes (9): ACK theo action (shutdown vs cancel), Barrier marker tăng dần thay PingMs cố định, Ownership ledger ràng buộc instance phiên, Đồng hồ ledger điều khiển được, OC-01 / WB-06R — Kiểm thử ACK theo action, TTL countdown và ownership ledger, TTL shutdown = pendingTtl + countdown, Finding: dùng chung tập ACK cho shutdown và cancel, Review WB-06 và bàn giao OC-01 (+1 more)

### Community 60 - "Heartbeat PONG Timeout"
Cohesion: 0.31
Nodes (9): Hết hạn PONG đóng socket và dọn tài nguyên, OC-03 / P2c1 — Heartbeat Server phát hiện phiên không trả PONG, Một probe đang chờ mỗi chu kỳ, TcpHeartbeatTests, TcpPongTimeoutMs, Token correlation bằng SentAtUnixMs, Hiệu chỉnh bound phát hiện heartbeat (interval + send + pong + scheduler), Codex nghiệm thu OC-03 (+1 more)

### Community 61 - "Agent TCP Lifecycle Ownership"
Cohesion: 0.33
Nodes (9): Ownership phiên qua AsyncLocal TcpConnection, OC-04 / P2c2 — Vòng đời kết nối TCP phía Agent, TcpClientAgentLifecycleTests, Deadline ghi gồm lock + write, Abort huỷ lifetime token, TcpConnection.Lifetime CTS, OC-04R — Sửa cancellation ACK theo phiên, Finding: ACK thiếu token vòng đời phiên (+1 more)

### Community 62 - "Development Roadmap K0-K5"
Cohesion: 0.33
Nodes (7): Đánh giá và kế hoạch phát triển (K0–K5), Lộ trình K0–K5: protocol → ACK → retry → trust → đóng gói, P3a — thiết kế trust, TLS và fail-closed, Xoay vòng chứng chỉ/key và phân phối tin cậy, Threat model: MITM, giả mạo agent, replay, lộ key, Thiết kế TLS/mTLS cho TCP control + discovery, Trust boundary Server ↔ Agent ↔ Dashboard

### Community 65 - "F02 Stream & Architecture Report"
Cohesion: 0.39
Nodes (7): Báo cáo đánh giá kiến trúc Nega tại commit 54eb871, Nhật ký 2026-12-03: Báo cáo đánh giá kiến trúc Nega, F02 - Truyền Luồng Màn Hình JPEG Qua TCP và Zoom HD, F02 - Truyền luồng màn hình JPEG qua TCP và Zoom HD, Grid (480x270, 45%, 3 FPS) và Zoom HD (960x540, 75%, 10 FPS), LatestFrameSlot - hàng đợi 1 phần tử chống Buffer Bloat, SimpleJpegEncoder - JPEG Baseline thuần C#

### Community 66 - "Handshake Deadline & Concurrency"
Cohesion: 0.29
Nodes (7): Luồng ảnh thích ứng Grid View và Zoom HD, Mô hình băng thông định lượng cho 15–30 máy LAN, Trần 64 kết nối TCP đang sống, Seam ReplacementWaitOverride cho đường thay phiên, WB-04 — P1c deadline handshake và trần kết nối TCP, Dispatch song song hữu hạn (SemaphoreSlim, trần 8), WB-05 — P2a deadline gửi và phát lệnh độc lập

### Community 67 - "WB-04 Review Findings"
Cohesion: 0.29
Nodes (7): Finding R2: đường callback/thay phiên chưa kiểm chứng, Review WB-04 — bổ sung bằng chứng deadline, Finding R1: test trickle pass vì sai giao thức, Trần kết nối TCP và thu hồi slot, Deadline handshake, TEST-WB04 — Deadline handshake và trần kết nối TCP, Hiệu chỉnh TC-WB04-04 không hợp lệ

### Community 68 - "WB-05 Dispatch Review"
Cohesion: 0.29
Nodes (7): Finding: test dispatch chưa chứng minh trần concurrency, Review WB-05 — thiếu bằng chứng trần dispatch, Seam ReplacementWaitOverride, Trần dispatch concurrency theo đợt, TEST-WB05 — Deadline gửi và phát lệnh độc lập, Deadline gửi bao gồm chờ write lock, Seam WriteOverride (thay bước ghi)

### Community 70 - "Presentation Outline & Evidence"
Cohesion: 0.29
Nodes (4): Outline thuyết trình bảo vệ đồ án Nega (9 slide, 8–10 phút), Bằng chứng loopback: full suite 222/222, targeted 25/25, Bảo mật: HMAC packet auth, admin PIN, share/invite token, Tăng trưởng kiểm thử 34 → 222/222

### Community 72 - "Discovery Message Model"
Cohesion: 0.29
Nodes (6): UdpDiscoverMessage, AuthTag, ServerName, TcpPort, TimestampUnixMs, Type

### Community 73 - "Liveness Watchdog & Fail-safe"
Cohesion: 0.53
Nodes (6): Fail-safe unlock độc lập connect/reconnect, LivenessWatchdogLoopAsync, OC-05 / P2c3 — Watchdog liveness Agent và fail-safe độc lập reconnect, TcpClientAgentWatchdogTests, Publish _activeConnection sau khi khởi tạo mốc phiên, Một nguồn trạng thái khóa (FailSafeState)

### Community 74 - "Fail-safe Clock Split"
Cohesion: 0.40
Nodes (6): Tách đồng hồ fail-safe và đồng hồ phiên, OC-05R — Sửa fail-safe/liveness theo disposition, Session inbound grace = 2 × liveness, Finding: đồng hồ global làm phiên reconnect bị abort sớm, Finding: cập nhật policy trước validation, Review OC-05 — yêu cầu sửa OC-05R

### Community 75 - "WB-10R Registration Fixes"
Cohesion: 0.33
Nodes (3): WB-10R — sửa R1–R3 sau review T3, PendingCommandRegistration — danh tính generation của một lần đăng ký, TryAdd không phải API làm mới descriptor (hệ quả cho T4)

### Community 76 - "Benchmark Data Conventions"
Cohesion: 0.33
Nodes (6): Quy ước tên dữ liệu thô YYYY-MM-DD-BENCH-xx, Thư mục Dữ Liệu Thô (du-lieu-tho/), Chỉ số Dropped/Conflated Frames — ghi đè LatestFrameSlot, Khung chỉ số trọng tâm Nega: băng thông, latency, RTT, CPU/RAM, Báo Cáo Đo Đạc Dữ Liệu & Benchmark Hiệu Năng, Mẫu báo cáo đo đạc dữ liệu BENCH-xx

### Community 78 - "Dedup Decisions"
Cohesion: 0.33
Nodes (6): DedupDecision, CapacityFull, Conflict, DuplicateCompleted, DuplicateRunning, Execute

### Community 79 - "Telemetry Tests & Env"
Cohesion: 0.40
Nodes (5): TelemetryAndNetworkTests (2 case), Cấu hình biến môi trường .env (NEGA_*), Cổng mạng UDP 9999 / TCP 8888 / HTTP 5050, Sự cố 01 — SO_REUSEPORT UDP đa tiến trình trên macOS, Danh mục kiểm tra triển khai hạ tầng phòng máy

### Community 82 - "Docusaurus TS Config"
Cohesion: 0.40
Nodes (4): compilerOptions, baseUrl, extends, @docusaurus/tsconfig

### Community 83 - "Nega Logo Assets"
Cohesion: 1.00
Nodes (4): Nega logo asset (repository root assets folder), Nega Logo Mark (purple gradient ribbon 'N' on dark rounded tile), Nega logo asset served by Nega.Server static web root, Nega logo asset for the marketing website (static/img)

### Community 84 - "Evidence Index Conventions"
Cohesion: 0.50
Nodes (4): Quy ước tên minh chứng YYYY-MM-DD-EVD-xx, Danh Mục Minh Chứng Thực Tế (Evidence Index), Thư mục Hình Ảnh Minh Chứng (hinh-anh/), Thư mục Log Hệ Thống (logs/)

### Community 85 - "Technical Notes & Ports"
Cohesion: 0.50
Nodes (3): Ghi Chú Kỹ Thuật & Lệnh Hay Dùng, Bản đồ cổng Nega: 5050 HTTP, 8888 TCP, 9999 UDP, Kiến trúc Nega: 4 thành phần, 3 tiến trình khả dĩ

### Community 86 - "Command Dispositions"
Cohesion: 0.50
Nodes (4): CommandDisposition, Applied, Duplicate, Rejected

### Community 87 - "Command Families"
Cohesion: 0.50
Nodes (4): CommandFamily, Alert, Lock, Shutdown

### Community 88 - "Testing Log & Checklist"
Cohesion: 0.67
Nodes (3): Checklist kiểm thử chức năng F01–F08, Kế Hoạch & Kết Quả Kiểm Thử (Testing Log), Mẫu báo cáo phiên kiểm thử TEST-xx

## Knowledge Gaps
- **384 isolated node(s):** `IsLocked`, `AfterOnLockAppliedForTest`, `ActiveAlertTitle`, `ActiveAlertMessage`, `ShutdownRemainingSeconds` (+379 more)
  These have ≤1 connection - possible missing edges or undocumented components. (Counts symbols only; 503 node(s) total have ≤1 connection when file, concept and rationale nodes are included.)
- **17 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `ACK semantics: Sent (đã gửi) vs Applied (đã thực thi)` connect `WorkBuddy Assessment & Test Plan` to `Dashboard Web UI`, `Pending Queue Structures`, `Command Dedup Records`, `Telemetry & Stream Config`, `P0-P6 Delivery Tracker`, `ACK/Retry Contract Design`?**
  _High betweenness centrality (0.060) - this node is a cross-community bridge._
- **Are the 116 inferred relationships involving `WorkstationRegistry` (e.g. with `PendingAckLedgerTests.Ack_AfterExpiry_IsRejectedAndEntryIsPurged()` and `PendingAckLedgerTests.Ack_ArrivingDuringWrite_IsAcceptedOnce()`) actually correct?**
  _`WorkstationRegistry` has 116 INFERRED edges - model-reasoned connections that need verification._
- **What connects `IsLocked`, `AfterOnLockAppliedForTest`, `ActiveAlertTitle` to the rest of the system?**
  _384 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Test Fixtures & Protocol Types` be split into smaller, more focused modules?**
  _Cohesion score 0.09994297120045623 - nodes in this community are weakly interconnected._
- **Why does `TcpClientAgent` connect `Agent Fail-safe State` to `Test Fixtures & Protocol Types`, `.NET Project Namespaces`, `TCP Agent Lifecycle`, `Lock Command & Fail-safe`, `JPEG Encoder`, `Command Dedup Records`, `Telemetry & Stream Config`, `Packet Framing & Envelopes`, `Simulated Workstation Host`, `Agent Frame Sender Loop`, `Screen Capture Service`, `Command Receiver Loop`, `LatestFrameSlot Implementation`, `Agent Connection Loops`?**
  _High betweenness centrality (0.059) - this node is a cross-community bridge._
- **Are the 112 inferred relationships involving `TelemetryService` (e.g. with `PendingAckLedgerTests.Ack_AfterExpiry_IsRejectedAndEntryIsPurged()` and `PendingAckLedgerTests.Ack_ArrivingDuringWrite_IsAcceptedOnce()`) actually correct?**
  _`TelemetryService` has 112 INFERRED edges - model-reasoned connections that need verification._
- **Should `.NET Project Namespaces` be split into smaller, more focused modules?**
  _Cohesion score 0.050597460791635546 - nodes in this community are weakly interconnected._