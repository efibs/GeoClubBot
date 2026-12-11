# Base images pinned by digest for reproducible, tamper-evident builds.
# The :11.0 tag is kept in the comment for readability; Dependabot (docker ecosystem)
# raises PRs to bump these digests.
FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:bc0d6653979efba491ab3d6f589d691f96c309c3c3ef81325efa6978e7b7f242 AS base
RUN apt-get update && apt-get install -y curl libfontconfig1 libfreetype6 libpng16-16 libjpeg-turbo8 libgif7 libglu1-mesa && rm -rf /var/lib/apt/lists/*
USER 1654
# .NET 11's in-process crash report: when the process dies (unhandled exception, FailFast, a native
# crash in SkiaSharp), every thread's managed stack, the module list and the signal are written to
# stderr, i.e. to `docker logs`, which is all production keeps. No file and no core dump; it holds no
# environment variables or memory contents. Set it to 0 in the stack to turn it off.
ENV DOTNET_EnableCrashReport=1
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

# Build the Vue activity frontend; its static assets are bundled into the API's wwwroot below.
# The Discord client id is deliberately NOT baked in here — the frontend fetches it from the backend
# at runtime (see ActivityController.GetConfig) so this image stays generic and isn't locked to one
# Discord application. The .dockerignore excludes all .env files, keeping the build hermetic.
FROM node:26-alpine@sha256:aadf416b2cdce311a8811ba3f0608a61b77dbf997500e2eafe781b51f6a0b019 AS frontend
WORKDIR /activity
COPY GeoClubBot.Activity/package.json GeoClubBot.Activity/package-lock.json ./
RUN npm ci
COPY GeoClubBot.Activity/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:65f3c7c6a25a239ab3e6719f2896147e7b68242ff2d8818dd70498bde6ef8bea AS build
ARG BUILD_CONFIGURATION=Release
# The version the bot knows itself as (#573): the release tag (0.27.0) from the release workflow, dev-<sha> from
# the dev image's. Release notes are drafted on the first start of a new stable version, and /help shows it.
# Empty for a build without it: such a bot announces nothing.
ARG BOT_VERSION=
WORKDIR /src
COPY ["GeoClubBot.API/GeoClubBot.API.csproj", "GeoClubBot.API/"]
COPY ["Constants/Constants.csproj", "Constants/"]
COPY ["Configuration/Configuration.csproj", "Configuration/"]
COPY ["Extensions/Extensions.csproj", "Extensions/"]
COPY ["QuartzExtensions/QuartzExtensions.csproj", "QuartzExtensions/"]
COPY ["Utilities/Utilities.csproj", "Utilities/"]
COPY ["GeoClubBot.Domain/GeoClubBot.Domain.csproj", "GeoClubBot.Domain/"]
COPY ["GeoClubBot.Infrastructure/GeoClubBot.Infrastructure.csproj", "GeoClubBot.Infrastructure/"]
COPY ["GeoClubBot.Discord/GeoClubBot.Discord.csproj", "GeoClubBot.Discord/"]
COPY ["GeoClubBot.Application/GeoClubBot.Application.csproj", "GeoClubBot.Application/"]
RUN dotnet restore "GeoClubBot.API/GeoClubBot.API.csproj"
COPY . .
WORKDIR "/src/GeoClubBot.API"
RUN dotnet build "./GeoClubBot.API.csproj" -c $BUILD_CONFIGURATION -o /app/build "-p:BotVersion=$BOT_VERSION"

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
ARG BOT_VERSION=
RUN dotnet publish "./GeoClubBot.API.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false "-p:BotVersion=$BOT_VERSION"
# Bundle the built activity frontend so the API can serve it from wwwroot.
COPY --from=frontend /activity/dist /app/publish/wwwroot

FROM base AS final

WORKDIR /app
COPY --from=publish /app/publish .

# Created here, owned by the non-root runtime user, so that a named volume mounted over it inherits
# that ownership when Docker first seeds it. Without the directory existing in the image, the volume
# is created root-owned and the app cannot write into it: relayed guide images (ai-images), and
# Natural Earth's region outlines, downloaded once (ai-data, AI:Tools:RegionMap:DataDirectory).
RUN mkdir -p /app/ai-images /app/ai-data
ENTRYPOINT ["dotnet", "GeoClubBot.API.dll"]
