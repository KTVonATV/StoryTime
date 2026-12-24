FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build-api
WORKDIR /src
COPY . .
RUN dotnet restore src/StoryTime.Api/StoryTime.Api.csproj
RUN dotnet publish src/StoryTime.Api/StoryTime.Api.csproj -c Release -o /app/api

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build-web
WORKDIR /src
COPY . .
RUN dotnet restore src/StoryTime.Web/StoryTime.Web.csproj
RUN dotnet publish src/StoryTime.Web/StoryTime.Web.csproj -c Release -o /app/web

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS api
WORKDIR /app
COPY --from=build-api /app/api .
# Media storage mount point (#159). The image runs as root (no USER), so a fresh
# named volume mounted here is writable; creating it in the image means the
# volume is initialised from this directory and the path exists without a volume.
RUN mkdir -p /data/media
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "StoryTime.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS web
WORKDIR /app
COPY --from=build-web /app/web .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "StoryTime.Web.dll"]
