# syntax=docker/dockerfile:1
# Build context: the `src` folder  ->  docker build -f Services/Basket/Basket.API/Dockerfile -t <image> .

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
# non-root user provided by the base image; Kestrel listens on 8080 (ASPNETCORE_HTTP_PORTS)
USER $APP_UID
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["Services/Basket/Basket.API/Basket.API.csproj", "Services/Basket/Basket.API/"]
COPY ["BuildingBlocks/Common.Logging/Common.Logging.csproj", "BuildingBlocks/Common.Logging/"]
COPY ["BuildingBlocks/EventBus.Messages/EventBus.Messages.csproj", "BuildingBlocks/EventBus.Messages/"]
RUN dotnet restore "Services/Basket/Basket.API/Basket.API.csproj"
COPY . .
RUN dotnet publish "Services/Basket/Basket.API/Basket.API.csproj" -c $BUILD_CONFIGURATION -o /app/publish --no-restore /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Basket.API.dll"]
