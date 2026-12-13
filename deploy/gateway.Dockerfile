FROM mcr.microsoft.com/dotnet/sdk:10.0-azurelinux3.0-aot@sha256:9248d070039c02ce4fdc9ce5909a1bebd21ef8818d0b4c24ebd06e3ee3a0dfca AS build
WORKDIR /source
COPY . .
RUN dotnet restore src/RealtimeStack.Gateway --runtime linux-x64 --locked-mode \
 && dotnet publish src/RealtimeStack.Gateway -c Release -r linux-x64 --self-contained --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0.16-azurelinux3.0-distroless@sha256:46f49d5776bc9a20bb550331f299f7b525846d3e7b13fb4316a814382a62c1d0
WORKDIR /app
COPY --from=build /publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_EnableDiagnostics=0
USER 1654:1654
EXPOSE 8080
ENTRYPOINT ["./RealtimeStack.Gateway"]
