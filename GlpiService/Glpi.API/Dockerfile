# Dashboard GLPI — contexte Docker = racine du dépôt (voir docker-compose.yml, service glpi-backend).
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Kyntus.Identity.Jwt/Kyntus.Identity.Jwt.csproj Kyntus.Identity.Jwt/
COPY Kyntus.Iam/Kyntus.Iam.csproj Kyntus.Iam/
COPY GlpiService/Glpi.API/Glpi.API.csproj GlpiService/Glpi.API/

RUN dotnet restore "GlpiService/Glpi.API/Glpi.API.csproj"

COPY Kyntus.Identity.Jwt/ Kyntus.Identity.Jwt/
COPY Kyntus.Iam/ Kyntus.Iam/
COPY GlpiService/Glpi.API/ GlpiService/Glpi.API/

WORKDIR "/src/GlpiService/Glpi.API"
RUN dotnet build "Glpi.API.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "Glpi.API.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Glpi.API.dll"]
