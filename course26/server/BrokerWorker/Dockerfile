FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY server/ApplicationCore/Course26.ApplicationCore.csproj server/ApplicationCore/packages.lock.json ./server/ApplicationCore/
COPY server/Infrastructure/Course26.Infrastructure.csproj server/Infrastructure/packages.lock.json ./server/Infrastructure/
COPY server/BrokerWorker/Course26.BrokerWorker.csproj server/BrokerWorker/packages.lock.json ./server/BrokerWorker/
COPY .env ./
COPY server/Configuration ./server/Configuration
RUN dotnet restore server/BrokerWorker/Course26.BrokerWorker.csproj --locked-mode
COPY server/ApplicationCore ./server/ApplicationCore
COPY server/Infrastructure ./server/Infrastructure
COPY server/BrokerWorker ./server/BrokerWorker
RUN dotnet publish server/BrokerWorker/Course26.BrokerWorker.csproj -c Release --no-restore -o /out
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out ./
USER app
ENTRYPOINT ["dotnet", "Course26.BrokerWorker.dll"]
