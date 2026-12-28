FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/GameStore.Api/GameStore.Api.csproj", "src/GameStore.Api/"]
COPY ["src/GameStore.App/GameStore.App.csproj", "src/GameStore.App/"]
COPY ["src/GameStore.Data/GameStore.Data.csproj", "src/GameStore.Data/"]
COPY ["src/GameStore.Entities/GameStore.Entities.csproj", "src/GameStore.Entities/"]
COPY ["global.json", "./"]
RUN dotnet restore "src/GameStore.Api/GameStore.Api.csproj"

COPY . .
RUN dotnet publish "src/GameStore.Api/GameStore.Api.csproj" \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "GameStore.Api.dll"]
