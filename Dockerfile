FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    NUGET_PACKAGES=/nuget-cache
COPY ComicShelf.csproj ./
COPY nuget-cache/ /nuget-cache/
RUN dotnet restore ComicShelf.csproj -r linux-x64 --source /nuget-cache /p:NuGetAudit=false --verbosity normal
COPY . .
RUN dotnet publish ComicShelf.csproj -c Release -r linux-x64 --self-contained false -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ComicShelf.dll"]