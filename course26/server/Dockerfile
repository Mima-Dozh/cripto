FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY server/gRPC/Course26.Server.csproj ./server/gRPC/
COPY server/DataAccess/Course26.DataAccess.csproj ./server/DataAccess/
COPY server/ApplicationCore/Course26.ApplicationCore.csproj ./server/ApplicationCore/
COPY server/Infrastructure/Course26.Infrastructure.csproj ./server/Infrastructure/
COPY proto ./proto
COPY .env ./
COPY server/Configuration ./server/Configuration
RUN dotnet restore server/gRPC/Course26.Server.csproj
COPY server/ApplicationCore ./server/ApplicationCore
COPY server/Infrastructure ./server/Infrastructure
COPY server/gRPC/Program.cs server/gRPC/Startup.cs ./server/gRPC/
COPY server/gRPC/Services ./server/gRPC/Services
COPY server/DataAccess ./server/DataAccess
RUN dotnet publish server/gRPC/Course26.Server.csproj -c Release --no-restore -o /out
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out ./
RUN mkdir data && chown app:app data
USER app
ENTRYPOINT ["dotnet", "Course26.Server.dll"]
