FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ComicShelf.csproj ./
COPY nuget-cache/ /nuget-cache/
RUN dotnet restore ComicShelf.csproj --source /nuget-cache
COPY . .
RUN dotnet publish ComicShelf.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ComicShelf.dll"]