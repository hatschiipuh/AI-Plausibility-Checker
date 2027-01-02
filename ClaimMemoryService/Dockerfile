FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src
COPY ["ClaimMemoryService.Api/ClaimMemoryService.Api.csproj", "ClaimMemoryService.Api/"]
COPY ["ClaimMemoryService.Domain/ClaimMemoryService.Domain.csproj", "ClaimMemoryService.Domain/"]
COPY ["ClaimMemoryService.Infrastructure/ClaimMemoryService.Infrastructure.csproj", "ClaimMemoryService.Infrastructure/"]
RUN dotnet restore "ClaimMemoryService.Api/ClaimMemoryService.Api.csproj"
COPY . .
WORKDIR /src/ClaimMemoryService.Api
RUN dotnet publish "ClaimMemoryService.Api.csproj" --configuration Release --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .

# The database lives in /data. A new volume takes over the owner of this directory.
RUN install -d -o $APP_UID -g $APP_UID /data

USER $APP_UID

ENTRYPOINT ["dotnet", "ClaimMemoryService.Api.dll"]
