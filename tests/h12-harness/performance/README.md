# H12.5 isolated performance harness

Run from the project on the Mac: `/bin/bash tests/h12-harness/performance/run.sh`. Requires the previously verified cached H12.3 ARM64 image, exact local SDK and cached dependencies; refuses remote Docker and changed backend scope. Only isolated synthetic containers; no host API, database, devices or credentials. Inputs, checks, caveats and output paths: `docs/h12-performance-acceptance.md`. The runner resumes completed scales only when the exact image and evidence hashes match; it never promotes a failed scale.

`encoding/` is a standalone, database-free source-linked encoder benchmark, using the same SkiaSharp version and logo as the application. Its local results are captured separately from endpoint timings. No generated output should be committed.

H12.5A recovery of the three diagnosed local runs: `/bin/bash tests/h12-harness/performance/recover.sh`. This supersedes the original full `run.sh` for those runs. It verifies `.config/h125a/evidence.json` and the cached original image, uses the already built/tested DTO patch, and resumes only outstanding stages. Keep the protected patch and original evidence intact; do not delete or edit their hashes. The prior containers no longer exist, so fresh synthetic setup is required, not another load benchmark.
