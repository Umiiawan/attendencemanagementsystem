# Build only the curated source bundle, never mount the host repository at runtime.
# Official published Noble ARM64 SDK base. Install the project's exact feature band
# separately: global.json allows latestFeature, so the base SDK must not be selected.
FROM mcr.microsoft.com/dotnet/sdk:8.0.425-noble-arm64v8 AS backend
RUN test "$(uname -m)" = aarch64 && curl -fsSL --retry 2 https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh && \
    bash /tmp/dotnet-install.sh --version 8.0.134 --architecture arm64 --os linux --install-dir /opt/dotnet-pinned --no-path && \
    rm /tmp/dotnet-install.sh
ENV DOTNET_ROOT=/opt/dotnet-pinned PATH=/opt/dotnet-pinned:$PATH
WORKDIR /work
COPY source/ .
RUN test "$(dotnet --version)" = 8.0.134 && dotnet publish src/AttendanceSystem.Api -c Release -o /out/api --no-self-contained && dotnet publish src/AttendanceSystem.Worker -c Release -o /out/worker --no-self-contained && dotnet publish tools/AttendanceSystem.Setup -c Release -o /out/setup --no-self-contained && dotnet publish tools/AttendanceSystem.VendorTool -c Release -o /out/vendor --no-self-contained

FROM mcr.microsoft.com/playwright:v1.66.1-noble-arm64
USER root
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install --no-install-recommends -y postgresql iproute2 python3 curl apache2-utils openssl libicu74 && rm -rf /var/lib/apt/lists/*
COPY --from=backend /opt/dotnet-pinned /opt/dotnet-pinned
COPY --from=backend /out /opt/backend
ENV DOTNET_ROOT=/opt/dotnet-pinned PATH=/opt/dotnet-pinned:$PATH TZ=Asia/Karachi
COPY frontend /opt/legacy/frontend
RUN test "$(uname -m)" = aarch64 && test "$(dotnet --version)" = 8.0.134 && \
    node -e 'const fs=require("node:fs"),p="/opt/legacy/frontend/node_modules/playwright-core";if(process.arch!=="arm64"||require(p+"/package.json").version!=="1.66.1"||!fs.existsSync(require(p).chromium.executablePath()))process.exit(2)'
COPY fixture_zkteco_server.py /opt/legacy/fixture_zkteco_server.py
COPY runtime.sh seed.py /opt/legacy/
WORKDIR /opt/legacy
ENTRYPOINT ["/usr/bin/timeout","--signal=TERM","--kill-after=10s","30m","/bin/bash","/opt/legacy/runtime.sh"]
