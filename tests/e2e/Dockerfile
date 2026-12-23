# Builds and checks cs-ttt for Linux. Building on Ubuntu 22.04 keeps the binary usable on older distributions.
FROM ubuntu:22.04
COPY --from=mcr.microsoft.com/dotnet/sdk:11.0 /usr/share/dotnet /usr/share/dotnet
RUN ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet \
 && apt-get -qq update \
 && DEBIAN_FRONTEND=noninteractive apt-get -qq install -y --no-install-recommends \
      ca-certificates clang libssl3 zlib1g-dev git ripgrep libglib2.0-bin procps python3 python3-venv zsh vim-tiny less \
 && python3 -m venv /venv
COPY requirements.txt /tmp/
RUN /venv/bin/pip -q install -r /tmp/requirements.txt
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 LANG=C.UTF-8
