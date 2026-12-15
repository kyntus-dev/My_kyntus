# Lot 3 (v161) — Lance les tests automatiques dans des conteneurs jetables (aucun service n'est touché).
# Utilisé par scripts/tests/lancer_tests.sh ; les résultats sont exportés dans un dossier, l'image n'est pas gardée.

# ── Tests .NET ───────────────────────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS dotnet
WORKDIR /src
COPY . .
ARG PROJETS="tests/Kyntus.Iam.Tests/Kyntus.Iam.Tests.csproj PlanningService/Planning.UnitTests/Planning.UnitTests.csproj"
RUN mkdir -p /resultats && for p in $PROJETS; do \
      n=$(basename "$p" .csproj); \
      dotnet test "$p" --nologo --logger "console;verbosity=minimal" > "/resultats/$n.txt" 2>&1; \
      echo $? > "/resultats/$n.code"; \
    done; true

# ── Tests de l'interface (Angular / Vitest) ──────────────────────────────────────────────────────
FROM node:20-alpine AS front
WORKDIR /app
COPY projet_kyntus_service_planning-frontend/package*.json ./
RUN npm ci
COPY projet_kyntus_service_planning-frontend/ ./
# Les tests de parité avec le serveur lisent « ../PlanningService/… » (depuis /app : /PlanningService/…).
COPY PlanningService/Planning.Infrastructure/Services/PostesProduction.cs /PlanningService/Planning.Infrastructure/Services/PostesProduction.cs
RUN mkdir -p /resultats && (npx ng test --watch=false > /resultats/front.txt 2>&1; echo $? > /resultats/front.code)

# ── Export des résultats seulement ───────────────────────────────────────────────────────────────
FROM scratch
COPY --from=dotnet /resultats /dotnet
COPY --from=front /resultats /front
