FROM mcr.microsoft.com/dotnet/sdk:10.0-resolute@sha256:825d585ec4050d57b672947fb76ecd299c780d65142daada24b20b13cbadcca3 AS build
RUN apt-get update && apt-get install -y --no-install-recommends clang zlib1g-dev && rm -rf /var/lib/apt/lists/*
WORKDIR /source
COPY . .
RUN dotnet restore src/RealtimeStack.Gateway --runtime linux-x64 --locked-mode \
 && dotnet publish src/RealtimeStack.Gateway -c Release -r linux-x64 --self-contained --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0.16-resolute-chiseled@sha256:ad17f50c7d2e73e0e2d852442d78b0edf74618c63bf91d00cc73e16d5e96d56f
WORKDIR /app
COPY --from=build /publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_EnableDiagnostics=0
USER 1654:1654
EXPOSE 8080
ENTRYPOINT ["./RealtimeStack.Gateway"]
