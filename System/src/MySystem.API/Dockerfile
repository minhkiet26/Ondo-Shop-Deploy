FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["src/MySystem.API/MySystem.API.csproj", "src/MySystem.API/"]
COPY ["src/MySystem.Service/MySystem.Service.csproj", "src/MySystem.Service/"]
COPY ["src/MySystem.Repository/MySystem.Repository.csproj", "src/MySystem.Repository/"]
RUN dotnet restore "src/MySystem.API/MySystem.API.csproj"
COPY . .
WORKDIR "/src/src/MySystem.API"
RUN dotnet build "./MySystem.API.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./MySystem.API.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "MySystem.API.dll"]
