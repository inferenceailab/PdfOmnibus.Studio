# PdfOmnibus Studio in one image: the web app is built with Node, the server with the .NET SDK, and both run on the
# chiseled ASP.NET runtime image, which has no shell or package manager and runs as a non-root user.
#
#   docker build -t pdfomnibus-studio .
#   docker run --rm -p 8080:8080 pdfomnibus-studio

FROM node:26-alpine AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
# Builds into ../src/Studio/wwwroot.
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Studio/Studio.csproj src/Studio/
RUN dotnet restore src/Studio/Studio.csproj
COPY src/Studio/ src/Studio/
COPY --from=web /src/src/Studio/wwwroot/ src/Studio/wwwroot/
RUN dotnet publish src/Studio/Studio.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=server /app ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
ENTRYPOINT ["dotnet", "PdfOmnibus.Studio.dll"]
