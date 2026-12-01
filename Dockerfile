# Gve.Demo is a Blazor Web App made of two projects:
# - Gve.Demo/Gve.Demo: ASP.NET Core server host (the one to publish);
# - Gve.Demo/Gve.Demo.Client: WebAssembly client, referenced by the host and
#   published with it.
# In Release, Gve.Text and Gve.Migration come from NuGet packages, so the
# versions in Directory.Packages.props must be published before building.

# Stage 1: base (uses target platform architecture for ASP.NET runtime)
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
WORKDIR /app
EXPOSE 8080

# Stage 2: build/publish (SDK runs natively on host platform for speed)
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ["Directory.Packages.props", "Directory.Build.props", "./"]
# Copy the sources of both projects BEFORE restoring: the SDK references the
# package providing _framework/blazor.web.js only if it finds .razor files at
# restore time. Restoring from the csproj files alone, and then publishing
# with --no-restore, would build a site where that script is missing.
COPY ["Gve.Demo/", "Gve.Demo/"]

# Publish the host with its client. The output is portable (no -r), so it
# fits any target architecture and no RID is imposed on the browser client.
RUN dotnet publish "Gve.Demo/Gve.Demo/Gve.Demo.csproj" \
    -c Release \
    -p:UseAppHost=false \
    -o /app/publish

# Stage 3: final image
FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Gve.Demo.dll"]
