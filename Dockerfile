FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
ENV DOTNET_SYSTEM_NET_DISABLEIPV6=1
COPY ComicShelf.csproj ./
RUN dotnet restore ComicShelf.csproj --disable-parallel
COPY . .
RUN dotnet publish ComicShelf.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ComicShelf.dll"]