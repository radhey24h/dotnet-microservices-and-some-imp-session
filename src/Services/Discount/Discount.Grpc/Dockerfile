# syntax=docker/dockerfile:1
# Build context: the `src` folder  ->  docker build -f Services/Discount/Discount.Grpc/Dockerfile -t <image> .

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
# non-root user provided by the base image; Kestrel listens on 8080 (ASPNETCORE_HTTP_PORTS)
USER $APP_UID
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["Services/Discount/Discount.Grpc/Discount.Grpc.csproj", "Services/Discount/Discount.Grpc/"]
COPY ["BuildingBlocks/Common.Logging/Common.Logging.csproj", "BuildingBlocks/Common.Logging/"]
COPY ["Services/Discount/Discount.Core/Discount.Core.csproj", "Services/Discount/Discount.Core/"]
RUN dotnet restore "Services/Discount/Discount.Grpc/Discount.Grpc.csproj"
COPY . .
RUN dotnet publish "Services/Discount/Discount.Grpc/Discount.Grpc.csproj" -c $BUILD_CONFIGURATION -o /app/publish --no-restore /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Discount.Grpc.dll"]
