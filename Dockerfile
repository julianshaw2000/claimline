# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/Claimline.Core/Claimline.Core.csproj src/Claimline.Core/
COPY src/Claimline.Data/Claimline.Data.csproj src/Claimline.Data/
COPY src/Claimline.Web/Claimline.Web.csproj src/Claimline.Web/
RUN dotnet restore src/Claimline.Web/Claimline.Web.csproj

COPY src/ src/
RUN dotnet publish src/Claimline.Web/Claimline.Web.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false && \
    PKG_ROOT="$(dotnet nuget locals global-packages --list | sed -n 's/^global-packages: //p')" && \
    echo "NuGet global packages: $PKG_ROOT" && \
    mkdir -p /app/publish/wwwroot/_framework && \
    find "$PKG_ROOT" -type f \( -name 'blazor.web.js' -o -name 'blazor.server.js' \) -exec cp -f {} /app/publish/wwwroot/_framework/ \; && \
    ls -la /app/publish/wwwroot/_framework && \
    test -s /app/publish/wwwroot/_framework/blazor.web.js

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Claimline.Web.dll"]
