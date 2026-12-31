FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/Radar.Core/Radar.Core.csproj src/Radar.Core/
COPY src/Radar.Infrastructure/Radar.Infrastructure.csproj src/Radar.Infrastructure/
COPY src/Radar.Web/Radar.Web.csproj src/Radar.Web/
RUN dotnet restore src/Radar.Web/Radar.Web.csproj

COPY src/ src/
RUN dotnet publish src/Radar.Web/Radar.Web.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8443
ENTRYPOINT ["dotnet", "Radar.Web.dll"]
