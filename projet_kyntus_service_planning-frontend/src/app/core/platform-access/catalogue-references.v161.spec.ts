import { readdirSync, readFileSync, statSync } from 'node:fs';
import { existsSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { PLATFORM_SCREENS } from './platform-capability.catalog';

/**
 * Lot 3 (v161) — Cohérence du catalogue des droits côté écran.
 * Chaque menu ou page protégé par « ouvertureIam » doit désigner une rubrique qui existe : sinon la page ne
 * s'ouvrirait jamais par « Accès par rôle » / « Accès par compte ».
 */
function fichiersTs(dossier: string): string[] {
  return readdirSync(dossier).flatMap((nom) => {
    const chemin = join(dossier, nom);
    if (statSync(chemin).isDirectory()) return fichiersTs(chemin);
    return nom.endsWith('.ts') && !nom.endsWith('.spec.ts') ? [chemin] : [];
  });
}

describe('v161 — catalogue des droits (écran)', () => {
  const ids = PLATFORM_SCREENS.map((s) => s.id);

  it('chaque rubrique est déclarée une seule fois', () => {
    const doublons = ids.filter((id, i) => ids.indexOf(id) !== i);
    expect(doublons).toEqual([]);
  });

  it('chaque « ouvertureIam » des menus et des pages désigne une rubrique existante', () => {
    // Racine de l'application : « ng test » se lance depuis le dossier du projet (__dirname désigne le bundle de test).
    const app = resolve(process.cwd(), 'src/app');
    expect(existsSync(join(app, 'app.routes.ts'))).toBe(true);
    const references = new Set<string>();
    for (const f of fichiersTs(app)) {
      for (const m of readFileSync(f, 'utf8').matchAll(/ouvertureIam:\s*'([^']+)'/g)) references.add(m[1].split(':')[0]);
    }
    expect(references.size).toBeGreaterThan(20);
    expect([...references].filter((r) => !ids.includes(r))).toEqual([]);
  });
});
