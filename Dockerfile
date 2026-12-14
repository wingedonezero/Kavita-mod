# Kavita-mod image.
#
# The final stage is a copy of linuxserver.io's Kavita image
# (https://github.com/linuxserver/docker-kavita, GPL-3.0): same base, same packages,
# same /config layout, PUID/PGID handling and s6 start-up scripts (docker/root).
# The only difference is that Kavita is built from this repository instead of
# downloading upstream's release package. The two build stages follow upstream's
# own build.sh / monorepo-build.sh.

# ---- Web interface ----
# Node from AWS's mirror of Docker's official images (the same image; Docker Hub limits downloads for builds that are
# not logged in)
FROM public.ecr.aws/docker/library/node:24-bookworm AS ui
WORKDIR /src/UI/Web
COPY UI/Web/package.json UI/Web/package-lock.json ./
RUN npm ci --legacy-peer-deps
COPY UI/Web/ ./
RUN npm run prod

# ---- Server ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
WORKDIR /src
COPY . .
RUN dotnet publish Kavita.Server/Kavita.Server.csproj \
      -c Release --self-contained --runtime linux-x64 -o /out/Kavita
COPY --from=ui /src/UI/Web/dist/browser/ /out/Kavita/wwwroot/
RUN rm -rf /out/Kavita/BuildHost-net472 /out/Kavita/BuildHost-netcore /out/Kavita/config/cache-long && \
    mv /out/Kavita/Kavita.Server /out/Kavita/Kavita && \
    mkdir -p /out/Kavita/config && \
    cp Kavita.Server/config/appsettings.json /out/Kavita/config/appsettings-init.json && \
    cp INSTALL.txt /out/Kavita/README.txt && \
    cp LICENSE /out/Kavita/LICENSE.txt

# ---- Runtime (linuxserver.io layout) ----
FROM ghcr.io/linuxserver/baseimage-ubuntu:resolute

ARG BUILD_DATE
ARG VERSION
LABEL build_version="Kavita-mod version:- ${VERSION} Build-date:- ${BUILD_DATE}"
LABEL org.opencontainers.image.title="Kavita-mod" \
      org.opencontainers.image.licenses="GPL-3.0-only"

ENV HOME="/config"

RUN \
  apt-get update && \
  apt-get install -y \
    libjemalloc2 \
    libicu78 && \
  echo "**** clean up ****" && \
  rm -rf \
    /tmp/* \
    /var/lib/apt/lists/* \
    /var/tmp/*

COPY --from=server /out/Kavita /app/kavita

RUN \
  chmod +x /app/kavita/Kavita && \
  cp /app/kavita/config/appsettings-init.json /defaults/ && \
  rm -rf /app/kavita/config && \
  ln -s /config /app/kavita/config && \
  printf "Kavita-mod version: ${VERSION}\nBuild-date: ${BUILD_DATE}" > /build_version

COPY docker/root/ /

EXPOSE 5000
