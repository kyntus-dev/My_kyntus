#!/usr/bin/env bash
# Lot 3 (v161) — Lance les tests automatiques de MyKyntus et affiche un résumé.
#   bash scripts/tests/lancer_tests.sh [--tout]
# Sans option : droits (Kyntus.Iam.Tests), Planning (Planning.UnitTests) et interface (Angular).
# --tout : en plus, tous les autres projets de tests unitaires et d'architecture des services.
# Rien n'est modifié : les tests tournent dans des conteneurs jetables, aucun service n'est redémarré.
set -uo pipefail
RACINE=$(cd "$(dirname "$(readlink -f "$0")")/../.." && pwd)
cd "$RACINE" || exit 1
SORTIE=$(mktemp -d); trap 'rm -rf "$SORTIE"' EXIT
ARGS=()
if [ "${1:-}" = "--tout" ]; then
  PROJETS="tests/Kyntus.Iam.Tests/Kyntus.Iam.Tests.csproj $(find . -path ./node_modules -prune -o \( -name '*UnitTests.csproj' -o -name '*ArchitectureTests.csproj' -o -name 'Glpi.Tests.csproj' \) -print | sed 's#^\./##' | sort | tr '\n' ' ')"
  ARGS=(--build-arg "PROJETS=$PROJETS")
fi
echo "Tests en cours ($(date +%H:%M)) — quelques minutes ; la première fois, les paquets de test sont téléchargés…"
if ! DOCKER_BUILDKIT=1 docker build -f scripts/tests/tests.Dockerfile "${ARGS[@]}" --output "type=local,dest=$SORTIE" . > "$SORTIE.build.log" 2>&1; then
  echo "Lancement impossible :"; grep -E "ERROR|error" "$SORTIE.build.log" | tail -15; rm -f "$SORTIE.build.log"; exit 2
fi
rm -f "$SORTIE.build.log"
ECHEC=0
echo
echo "=== Résultats ==="
for f in "$SORTIE"/dotnet/*.txt; do
  n=$(basename "$f" .txt); code=$(cat "$SORTIE/dotnet/$n.code" 2>/dev/null || echo "?")
  bilan=$(grep -E "(Passed|Failed|Réussi|Échec)!? *-" "$f" | tail -1 | sed -E 's/^ *//')
  [ -n "$bilan" ] || bilan=$(grep -E "error [A-Z]+[0-9]+" "$f" | head -1)
  if [ "$code" = 0 ]; then echo "  OK     $n : $bilan"; else echo "  ÉCHEC  $n : ${bilan:-voir le détail}"; ECHEC=1
    grep -E "^\s+(Failed|Échec) |\[FAIL\]|error [A-Z]+[0-9]+" "$f" | sed -E 's/^\s+//' | head -10 | sed 's/^/           /'; fi
done
code=$(cat "$SORTIE/front/front.code" 2>/dev/null || echo "?")
bilan=$(sed -E 's/\x1b\[[0-9;]*m//g' "$SORTIE/front/front.txt" | grep -E "^\s+Tests\s" | tail -1 | sed -E 's/^\s+//')
if [ "$code" = 0 ]; then echo "  OK     interface (Angular) : $bilan"; else echo "  ÉCHEC  interface (Angular) : ${bilan:-voir le détail}"; ECHEC=1
  sed -E 's/\x1b\[[0-9;]*m//g' "$SORTIE/front/front.txt" | grep -E "^ FAIL " | sort -u | head -10 | sed 's/^ FAIL /           /'; fi
DETAIL=~/resultats_tests_$(date +%Y%m%d_%H%M%S)
mkdir -p "$DETAIL" && cp -r "$SORTIE"/* "$DETAIL"/ && echo && echo "Détail complet : $DETAIL"
exit $ECHEC
