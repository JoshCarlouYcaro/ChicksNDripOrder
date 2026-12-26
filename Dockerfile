# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ChicksNDrip.csproj ./
RUN dotnet restore ChicksNDrip.csproj
COPY . .
RUN dotnet publish ChicksNDrip.csproj -c Release -o /app/publish /p:UseAppHost=false --no-restore

# ---- runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends tzdata && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:10000 \
    APP_TIMEZONE=Asia/Manila \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 10000
# Runs as root on purpose so a mounted disk (UPLOAD_PATH) is writable.
ENTRYPOINT ["dotnet", "ChicksNDrip.dll"]
