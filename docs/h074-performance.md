# H07.4 performance measurements

Measured by `scripts/verify-performance.sh` on 2026-12-22 on the development host:

- macOS arm64, .NET SDK 8.0.134, PostgreSQL 16.15 local server.
- API ran with `--no-build` after a separate debug build; timing is API process start to `/health` success.
- Synthetic data: 50 enabled devices, 10,000 then 100,000 attendance logs, 365 daily summaries.
- HTTP timings are `curl` total request times in seconds for three sequential requests (unwarmed first request plus two repeats). They are not production benchmarks.

| Measurement | Result |
|---|---|
| API startup (process start to healthy) | 2.124 s |
| API RSS after startup (kB) | 219,696 |
| API RSS after 100,000 attendance rows (kB) | 248,000 |
| `GET /api/v1/devices?page=1&pageSize=100` with 50 devices | 0.0771 s / 0.0085 s / 0.0141 s |
| `GET /api/v1/attendance/dashboard` 7 days + 365 summaries | 0.0975 s / 0.0115 s / 0.0085 s |
| `GET /api/v1/attendance/logs?page=1&pageSize=25` with 10,000 logs | 0.0402 s / 0.0093 s / 0.0092 s |
| `GET /api/v1/attendance/monthly` | 0.0187 s / 0.0072 s / 0.0107 s |
| `GET /api/v1/employees?page=1&pageSize=25` | 0.0375 s / 0.0099 s / 0.0087 s |
| `GET /api/v1/attendance/logs?page=1&pageSize=25` with 100,000 logs | 0.0180 s / 0.0136 s / 0.0138 s |
| `GET /api/v1/attendance/logs?date=<today>&page=1&pageSize=25` with 100,000 logs | 0.0177 s / 0.0075 s / 0.0064 s |

## Not measured in H07.4

- Physical-device synchronization duration and ingestion throughput were not measured because no physical device was
  available and no process-level device fixture was retained in this pass.
- SignalR end-to-end latency was observed only qualitatively in browser tests (dashboard refresh without manual
  reload); a timestamped latency distribution was not instrumented.
- Real-network automatic discovery duration was not benchmarked. Tests use controlled providers/interfaces and
  explicitly avoid scanning uncontrolled networks.
- Image thumbnail generation timing and 1/10/25/50-device full matrix were not benchmarked beyond the 50-device list
  query above.

These gaps are reported rather than estimated.
