FROM mcr.microsoft.com/dotnet/sdk:10.0-azurelinux3.0@sha256:aa3133453686c0b46e594991b9ab14316a411273f00ae8ff9025f1a1f6c1d611 AS build
WORKDIR /source
COPY . .
RUN dotnet restore src/RealtimeStack.Accounts --locked-mode \
 && dotnet publish src/RealtimeStack.Accounts -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-azurelinux3.0-distroless@sha256:7a37efa64ad2b50be3f8813042f02a880cd30f63e0c0489df7956f13654fe429
WORKDIR /app
COPY --from=build /publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_EnableDiagnostics=0
USER 1654:1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "RealtimeStack.Accounts.dll"]
