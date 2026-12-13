FROM mcr.microsoft.com/dotnet/sdk:10.0-resolute@sha256:825d585ec4050d57b672947fb76ecd299c780d65142daada24b20b13cbadcca3 AS build
WORKDIR /source
COPY . .
RUN dotnet restore src/RealtimeStack.Accounts --locked-mode \
 && dotnet publish src/RealtimeStack.Accounts -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-resolute-chiseled@sha256:1632afc7d5bc11af4ab7b8d581ba113857a2510f3f8b86da6fd31020147d6905
WORKDIR /app
COPY --from=build /publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_EnableDiagnostics=0
USER 1654:1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "RealtimeStack.Accounts.dll"]
