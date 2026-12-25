# H09 — Device Compatibility Matrix

Support levels per manufacturer/protocol are explicit. Empty cells are not claimed.

| Capability | ZKTeco TCP | Hikvision ISAPI | Other |
|---|---|---|---|
| Network discovery (multi-port) | Yes (port 4370 hint) | Yes (80/443/8000/8080 hint) | Generic bounded probing |
| Protocol identification | Implemented (read-only handshake, fixtures) | Implemented (read-only ISAPI, fixtures) | Deferred |
| Authentication | Communication key | Digest/Basic | Deferred |
| Device metadata (model/serial/firmware) | Yes (when handshake succeeds) | Yes (ISAPI deviceInfo) | Deferred |
| Attendance retrieval | Yes (existing read-only driver) | Yes (existing driver) | — |
| Historical attendance | Yes | Yes | — |
| Incremental synchronization | Existing checkpoints | Existing checkpoints | — |
| Device clock reading | Not implemented | Not implemented | — |
| Employee identifier support | Existing attendance mapping | Existing driver | — |
| Event snapshot availability | Not implemented | Not implemented | — |
| Connection health | Yes | Yes | — |
| Physical verification | **Pending** | **Pending** | **Pending** |

## Support classification

| Vendor/Protocol | Level | Notes |
|---|---|---|
| ZKTeco TCP | 2 — implemented with protocol fixtures; physical verification pending | Reuses `ZKTecoDriver` read-only handshake. |
| Hikvision ISAPI | 2 — implemented with protocol fixtures; physical verification pending | Reuses `HikvisionDriver` (safe XML, no redirects, TLS validation). |
| ZKTeco UDP/broadcast discovery | Deferred | No validated packet-format fixture. |
| Hikvision SADP | Deferred | Requires validated SADP documentation/fixtures. |
| mDNS / SSDP / ONVIF WS-Discovery | Discovery only | Implemented in H09.3.1; not attendance adapters. |
| Dahua CGI | Implemented, fixture-verified (in-process xUnit) | Read-only ASI access records only; no attendance claim. |
| Anviz / Suprema / eSSL / Realtime / Nitgen | Unsupported / not implemented | Insufficient validated documentation/SDK; see H09.4 matrix. |

`AM`-branded / OEM terminals: protocol is determined from the validated handshake, not the
visible branding. A verified ZKTeco-compatible handshake is reported as protocol compatibility,
separate from the physical manufacturer identity.

## Distinctions kept separate

- Physical manufacturer ≠ network hardware manufacturer (MAC OUI) ≠ communication protocol.
- Protocol verified ≠ attendance compatible (capability is reported independently).
- Fixtures ≠ physical hardware verification.

## Discovery provider support (H09.3.1)

| Provider | Status |
|---|---|
| Bounded multi-port TCP | Implemented |
| Neighbor/ARP table | Implemented |
| mDNS / DNS-SD (RFC 6762/6763) | Implemented |
| SSDP / UPnP | Implemented |
| ONVIF WS-Discovery | Implemented |
| Hikvision SADP | Deferred (no validated wire fixtures) |
| ZKTeco UDP/broadcast | Deferred (no validated wire fixtures) |

Discovery support does not imply attendance synchronization support.

## H09.4 — researched vendor capability matrix (2026-12-25)

This section supersedes earlier "Other"/Dahua deferred entries. **No real device has been tested.** `I` = implemented; fixture verification evidence and any remaining regression gates are listed below and in TASK_STATE.md (not hardware verification); `S` = requires proprietary SDK; `D` = requires vendor documentation/model confirmation; `U` = unsupported by this application; `?` = unverified. Manufacturer documentation describes possible product features, not verified application support. No proprietary binaries installed or redistributed.

| Vendor / documented family (no hardware-verified models) | Firmware, protocol, default/configurable ports | Authentication; SDK / licensing / platforms | Attendance pull / push | Employee sync / snapshots | Offline recovery / evidence / blocker |
|---|---|---|---|---|---|
| ZKTeco K-series (K50 documented TCP/IP; fixture K50-style) | Minimum firmware unknown; existing TCP protocol 4370 typical/configurable; ADMS HTTP(S) server port configurable (vendor software example 8088) | Numeric communication key; managed TCP driver, no SDK binary; Windows/macOS compile path. Vendor PUSH SDK rights not confirmed | I / ? (existing ZKTeco push route is not a universal firmware guarantee) | U / U | I existing checkpoints/dedup/backoff; test/hardware gate pending; [Z1–Z3] |
| Hikvision DS-K1T341A series | ISAPI HTTP(S), 80/443 typical/configurable; 8000 is private SDK port, not proof of ISAPI; firmware version must expose endpoints, minimum unverified | Digest/Basic, normal TLS validation; managed HTTP, Windows/macOS compile path; private SDK not included | I explicit attendance-status only / D | I existing employee/card operations / D | I existing checkpoints/dedup/backoff; fixture and real-model gates pending; [H1–H2] |
| Dahua ASI3xxx/6xxx/7xxx CGI device families | CGI HTTP(S) 80/443 defaults, configurable; 37777 native TCP requires SDK; minimum firmware unverified, CGI must be enabled; manufacturer-authored metadata reference is IPC-specific, so supported ASI firmware must pass live metadata and record probe | Managed HTTP Digest/Basic challenge, fixed local IP, no redirects/proxy, TLS unchanged. No NetSDK binary, native Windows sample and redistribution rights unverified. Windows/macOS managed implementation | U attendance (no documented T&A status in record format); **I access-event pull only** / D real-time subscription not implemented | D / D (URL ignored, no snapshot retrieval) | I bounded UTC record-window retrieval, explicit failure on saturation, stable record ID, shared access ingestion/dedup and durable cursor. Firmware/hardware pending; [D1–D4] |
| Anviz CrossChex Standard; C2 KA/SC011 are SDK discussion examples, not confirmed attendance terminals | ACP / vendor SDK; configurable client IP port example 5010; model and firmware/wire protocol D | S / D for auth, license and SDK redistribution; Windows CrossChex desktop, macOS SDK not confirmed | S / D | S / D | ?; acquire official on-site SDK, protocol/ABI docs, redistribution terms, supported model/firmware and event fixture; [A1–A3] |
| Suprema BioStar 2 compatible device families | BioStar Device SDK; exact port/model/firmware/auth mapping D | S native `BS_SDK_V2.dll` (Windows x86/x64), `.so` (Linux x86/x64); no macOS library shown; redistribution terms/architecture not confirmed | S (record-ID log API) / S (log monitoring) | S / S (image-log API v2.5.0+) | ?; native SDK and legally usable package, model/firmware plus event fixture required; no native binding shipped; [S1–S2] |
| eSSL Face-MB160 (vendor sheet), eBioserver/eTimeTrackLite | TCP/IP + push documented for Face-MB160; local middleware API, ports/firmware/field definitions D | D middleware auth and API license; Windows server supported by vendor; macOS direct SDK unconfirmed; no middleware distributed | D / D (device-to-vendor middleware documented) | D / D | ?; get local eBioserver API specification/sample account and model firmware/redistribution license. No assumption of ZKTeco compatibility; [E1–E2] |
| Realtime (exact model unknown) | Public official ERP integration points to hosted HTTPS endpoint, not a verified local device protocol; local ports/firmware D | API key/ERP credentials; hosted API not suitable as mandatory offline dependency, local SDK/license/platform D | D / D | D / D | ?; obtain local device SDK or LAN protocol documentation and terms; hosted API intentionally not integrated; [R1] |
| Nitgen eNBioAccess-T1 (reseller installation guide only) | Access Manager Professional mentioned; terminal wire protocol, ports, firmware D | S/D; primary manufacturer SDK ABI, access log API, license and Windows/macOS support not retrieved; third-party PC scanner SDK does not prove terminal support | D / D | D / D | ?; official terminal-specific SDK and redistribution rights, model/firmware, auth and log fixture required; [N1] (secondary only) |
| AM/OEM/rebranded (AMF-22F seller example, exact device unknown) | D; LAN capability and open port do not identify protocol; exact model/firmware/ports unknown | D; vendor manual or verified compatible protocol needed; no OEM brand alias to ZKTeco; platform/licensing unknown | ? / ? | ? / ? | ?; obtain manufacturer label, manual, exact model/firmware and authenticated protocol evidence. Can use an existing driver only after protocol is verified; [O1] secondary only |

### Research evidence (manufacturer sources unless otherwise noted)

- Z1: [ZKTeco K50 regional product page](https://www.zkteco.eg/KSeries/K50?lang=en); TCP/IP and local T&A storage, no specific firmware compatibility claim.
- Z2: [ZKTeco communication/ADMS FAQ](https://www.zkteco.com/en/faq); push modes are distinct and server port configurable.
- Z3: [ZKTeco SDK download catalog](https://www.zkteco.com/en/SDK), [PUSH SDK catalog](https://www.zkteco.com/en/PUSHSDK); availability is not redistribution permission.
- H1: [Hikvision model-specific ISAPI guide portal](https://tpp.hikvision.com/download/ISAPI_OTAP); [HikCentral port explanation](https://www.hikvision.com/content/dam/hikvision/products/S000000001/S000001367/S000001370/S000001369/OFR008288/M000053749/User_Manual/UD30610B_HikCentral-Access-Control-Web-Client_User-Manual_V2.0.0_20221116.PDF#page=66).
- H2: [DS-K1T341A user manual, features](https://assets.hikvision.com/prd/public/all/doc/m000039878/UD17594B-E_Baseline_DS-K1T341A-Series-Face-Recognition-Terminal_User-Manual_V3.3_20230802.pdf#page=14); explicit attendance modes and ISAPI/ISUP.
- D1: [Dahua Access Control Products Integration Instruction v1.0](https://files.dahua.support/Solutions/Access%20Control%20Solution/Integration/DAHUA%20ACCESS%20CONTROL%20PRODUCTS%20INTEGRATION%20INSTRUCTION%20Ver1.0.pdf), CGI section pp. 4, 10–13: families, offline records, UTC seconds, counts, record number and overlapping results; manufacturer-authored support document.
- D2: [Dahua Access Controller User Manual v1.0.6](https://materialfile.dahuasecurity.com/uploads/cpq/DOR/PUM0006873/202502/Dahua_Access_Controller_User_27s_Manual_V1.0.6.pdf#page=63), configured ports.
- D3: [Dahua-authored HTTP API for IPC v1.67, mirrored copy](https://gizmoware.net/easyptz/DAHUA_HTTP_API_FOR_IPC%20V1.67.pdf), sections 3 (HTTP authentication) and 9.8.7–9.8.9 (metadata). This is a secondary-hosted manufacturer document for video products, **not** a model-specific ASI firmware guarantee; runtime record-probe requirement addresses that limitation conservatively.
- D4: [Dahua Security System Integration Solution](https://materialfile.dahuasecurity.com/uploads/file/20250326/20250326172706_14341.pdf#page=14); optional DSS middleware/SDK, not used here.
- A1: [Anviz SDK/API overview](https://www.anviz.com/technology.html); A2: [CrossChex Standard manual](https://www.anviz.com/file/download/927/647669_CrossChex_Standard_User_Manual_V1.0_EN.pdf#page=19); A3: [Anviz-hosted community SDK guidance](https://community.anviz.com/t/integration-help-syncing-access-codes-with-c2-ka-keypads-and-sc011-controller/2350).
- S1: [Suprema SDK package and OS support](https://docs.supremainc.com/en/developer/biostar_sdk/getting_started/); S2: [log management API](https://docs.supremainc.com/en/developer/biostar_sdk/log_management_api).
- E1: [eSSL eBioserver](https://esslsecurity.com/eSSL-eBioserver-New); E2: [Face-MB160 product PDF](https://dev.esslsecurity.com/storage/app/media/face/Face-MB160.pdf).
- R1: [Realtime Biometrics official API](https://www.realtimebiometrics.com/integrations/biometrics-api); hosted ERP endpoint and key provisioning.
- N1: [Nitgen T1 installation guide (reseller; not authoritative SDK documentation)](https://service.bioenabletech.com/installation-guide/enbioaccess-t1). Searches of manufacturer domain did not yield usable terminal SDK docs.
- O1: [AMF-22F retailer product page (secondary)](https://aatechnologypvtltd.com/product/amf-22f-face-and-fingerprint-attendance-machine/); SDK advertised without protocol, version or license.

### Acceptance evidence rules

No vendor is hardware-verified. No exact firmware minimum has been inferred from a product sheet. Targeted in-process xUnit regression: 111 passed, including Dahua protocol/sync recovery, Hikvision mocked HTTP, existing ZKTeco provider/capability fixtures, duplicate prevention and unknown-employee quarantine. Live socket/TLS, full VSTest/integration, browser and database-backed recovery acceptance remain pending; detailed evidence is in `TASK_STATE.md`. Unsupported vendors remain unavailable in driver factory/UI; their open ports cannot verify a manufacturer or register an adapter. This matrix is not a recommendation to download unlicensed binaries.

## H09.4.2 — extended local middleware profiles (2026-12-25)

These entries supersede the older Anviz/Suprema unsupported rows **only for the explicitly named middleware protocols**, not for every model or direct/native connection. No physical device or vendor service has been tested; the HTTP fixtures are synthetic from the public specification. Vendor middleware stays customer-managed and is not redistributed.

| Profile | Implementation and configuration | Supported events / synchronization | Explicit limitations |
|---|---|---|---|
| `anviz-local` — Anviz Local Web API V1.0 | Local vendor SDK wrapper (default HTTPS 5011; JWT password). Operator connects terminal in local vendor service first; use numeric device ID in existing serial field. Command 23 lists connected terminals with type/version; verified-auth registration supports a single visible terminal; manual configuration selects ID. Discovery port hint and documented auth-shaped response never prove hardware. | Command 4 read-all, validates complete count, stable ID and exact terminal time zone. IN/OUT types 0/1 are attendance; door-open 128/129 are access only. Existing database dedup/checkpoint, restart/backoff and dashboard outbox. | Full bounded replay (up to 10,000 records and 2 MB response), not a destructive command-2 new-record pointer or true incremental network fetch. Replays older history by design, importing only new identities. Unknown types, ambiguous local DST, truncated response fail closed. No raw biometric data, control/employee writes, vendor webhook or remote UDP scanning. Model/firmware compatibility and commercial distribution/service terms require vendor confirmation; user supplies licensed local SDK service. |
| `suprema-biostar2` — BioStar 2 New Local API ≥2.7.10 | HTTPS default 443; login/session header; GET devices; terminal ID and status; model/firmware returned only when provided. Auth verification probes event search. No native SDK. | Bounded POST events/search by device ID and server receipt time, window subdivision, stable event ID, checkpoint of fully consumed receipt window. Access/authentication success and documented failures only; success is not a grant or a punch. Existing access stream persists and publishes dashboard events. | No verified attendance/T&A status mapping, door association or control, other system/door alarm event types, snapshots, push, user sync or direct terminal SDK. Requires local BioStar 2 server, trusted cert and read-permitted local account. The New Local API is documented free of charge; licensed advanced middleware features not required by this adapter. |
| eSSL | Official eTimeTrackLite local WebAPIService.asmx advertises GetTransactionsLog; no verified complete result/record/status/metadata schema obtained. | No functional adapter. | Need authorized local WSDL, example successful/failed/empty/truncated payloads including device serial/timezone/status, license terms and exact device model/firmware. A ZK reader or TCP port is not ZKTeco attendance protocol evidence. |
| Realtime | Official local Realsoft Web, Biometrics SDK PHP/Mongo v1 and Windows desktop downloads identified. | No functional adapter. | Need licensed offline SDK package/specification, local endpoints/auth/record schemas and exact model/firmware. Hosted API not used. |
| Nitgen | No authoritative terminal-specific log API/SDK ABI found. | No functional adapter. | Obtain licensed Access Manager terminal SDK, supported native OS/architecture, connection/auth/log fixtures and model/firmware. |
| AM/OEM | Existing ZKTeco-compatible handshake now returns no asserted physical manufacturer; registration uses verified protocol only. | Existing verified protocol adapters, only when compatible. | No brand alias, no universal device support. Need manual model/firmware/physical manufacturer evidence. |

Both new local middleware profiles require trusted TLS on a private/link-local IP, no redirect/proxy, no cloud calls. One registered terminal per IP/port due to the existing unique endpoint constraint; multiplexed terminal registration requires a future schema/identity change. Auto-discovery is limited to exposed default service ports and an authorized selected LAN interface; manual setup supports custom HTTPS ports. A generic HTTP 401 is not sufficient for a credential prompt. Neither service is installed or tested on this machine. Both integrate the existing worker/backoff and real-time event delivery infrastructure (not yet runtime-verified).

Reviewed extension seam: `IDeviceDriverRegistration` accepts only explicitly registered available driver implementations with declared capabilities; mismatched/absent implementations fail closed. `DeferredDeviceProtocols` gives specific blockers, not stub adapters. Native SDK bridges may be composed separately on supported platforms after license/ABI/model review; no dynamic loading of untrusted binaries.

### Additional official sources

- Anviz [Local Web API download](https://www.anviz.com/download/2748.html) and [Felix_Anviz's manufacturer-hosted V1.0 deployment, auth, commands and record example](https://community.anviz.com/t/anviz-local-web-api/2761). Vendor package provides Linux SDK middleware, Docker deployment guidance including Windows/macOS; exact deployment rights and architecture must be confirmed.
- Suprema [New Local API guide](https://support.supremainc.com/en/support/solutions/articles/24000047041--biostar-2-api-how-to-use-and-start-biostar-2-new-local-api), [login](https://support.supremainc.com/en/support/solutions/articles/24000072553--biostar-2-api-how-to-login-), [device listing and health status](https://support.supremainc.com/en/support/solutions/articles/24000091098--biostar-2-api-how-to-enroll-a-card-and-assign-it-to-a-user), [event search schema](https://support.supremainc.com/en/support/solutions/articles/24000072557-biostar-2-new-local-api-quick-start-guide-5-retrieve-log-data), [event type codes](https://docs.supremainc.com/en/developer/biostar_sdk/log_management_api), [API licensing](https://support.supremainc.com/en/support/solutions/articles/24000047721--biostar-2-license-policy-of-biostar2-api).
- eSSL [official local web integration](https://esslsecurity.com/etimetracklite-web-integration); public page provides endpoint and method name, but does not establish full safe response parser/capabilities. No demo endpoint contacted.
- Realtime [official software catalog](https://www.realtimebiometrics.com/software) (local software and PHP/Mongo SDK named; protocol details not published there).

### H09.5 fleet management
The fleet center now separates adapter capabilities, endpoint type (direct LAN or operator-managed local middleware), and last observed health. This does not change the verified model/firmware evidence in this matrix. Pending vendors and physical/runtime verification remain unchanged. See [fleet documentation](h095-fleet-management.md).
