# One image, two entry points: "web" and "collector".
FROM node:24-slim AS ui
WORKDIR /src/web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ src/
COPY --from=ui /src/src/YourFeed.Web/wwwroot src/YourFeed.Web/wwwroot
RUN dotnet publish src/YourFeed.Web -c Release -o /out/web \
 && dotnet publish src/YourFeed.Collector -c Release -o /out/collector

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# A process that crashes as the first one in a container can't end itself, so the container would hang.
RUN apt-get update && apt-get install -y --no-install-recommends tini && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/ ./
COPY start.sh ./
RUN chmod +x start.sh
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["tini", "--", "./start.sh"]
