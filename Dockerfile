# PdfOmnibus Studio in one image: the web app is built with Node, the server with the .NET SDK, and both run on the
# chiseled ASP.NET runtime image, which has no shell or package manager and runs as a non-root user.
#
#   docker build -t pdfomnibus-studio .
#   docker run --rm -p 8080:8080 pdfomnibus-studio
#
# The stages that build run on the build machine's platform: what they make is the same for amd64 and arm64. Only the
# last stage, which copies files and runs nothing, is per platform, so either image builds without emulation:
#
#   docker buildx build --platform linux/amd64,linux/arm64 -t pdfomnibus-studio .
#
# BuildKit sets BUILDPLATFORM to the build machine's platform. Docker's legacy builder doesn't, so it gets linux/amd64.
# (A default given with ARG would win over BuildKit's value.)

FROM --platform=${BUILDPLATFORM:-linux/amd64} node:26-alpine AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
# Builds into ../src/Studio/wwwroot.
RUN npm run build

FROM --platform=${BUILDPLATFORM:-linux/amd64} mcr.microsoft.com/dotnet/sdk:10.0 AS server
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Studio/Studio.csproj src/Studio/
RUN dotnet restore src/Studio/Studio.csproj
COPY src/Studio/ src/Studio/
COPY --from=web /src/src/Studio/wwwroot/ src/Studio/wwwroot/
# No native launcher: the image starts the app with dotnet, and a launcher would be for the build machine only.
RUN dotnet publish src/Studio/Studio.csproj --configuration Release --no-restore --output /app -p:UseAppHost=false

# The fallback font for form field values Helvetica can't show: WenQuanYi Micro Hei has Chinese, Japanese and Korean
# with Latin, Greek and Cyrillic, in one 5 MB file (Apache-2.0), from Ubuntu's fonts-wqy-microhei.
FROM --platform=${BUILDPLATFORM:-linux/amd64} mcr.microsoft.com/dotnet/sdk:10.0 AS fonts
RUN apt-get update \
    && apt-get install --yes --no-install-recommends fonts-wqy-microhei \
    && rm -rf /var/lib/apt/lists/*

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=server /app ./
COPY --from=fonts /usr/share/fonts/truetype/wqy/wqy-microhei.ttc /usr/share/fonts/truetype/wqy/
COPY --from=fonts /usr/share/doc/fonts-wqy-microhei/copyright /usr/share/doc/fonts-wqy-microhei/
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    Studio__FallbackFonts__0=/usr/share/fonts/truetype/wqy/wqy-microhei.ttc
EXPOSE 8080
ENTRYPOINT ["dotnet", "PdfOmnibus.Studio.dll"]
